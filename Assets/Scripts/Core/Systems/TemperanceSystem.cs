using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Temperance, the ship that comes over the map (Start: an encounter's EncounterSpec.Temperance). Owned by the battle
    /// (BattleSimulation.Temperance). It arrives ArrivesAt (60s in by default; an Omen's CONVERGE REALITIES brings it sooner: Hasten).
    /// From then on:
    ///   every BlastEvery seconds (TemperanceRules) an explosion is placed: centred on a random living unit (any side), moved
    ///   0..BlastSpread metres in a random direction; it goes off BlastDelay later, hitting everyone in
    ///   BlastRadius (BlastDamage, less Block; BlastStun). It can be dodged like any blast.
    ///   a squad unit that takes damage below the execution threshold (ExecuteThreshold of its max health at arrival,
    ///   ExecuteGrowth more each second, up to all of it) is marked by a beam: ExecuteWindup later it dies,
    ///   whatever happens meanwhile (no dodge, no Block, healed or not).
    /// What the screen shows comes from the TemperanceTimer / TemperanceArrived / TemperanceExecution events.
    /// </summary>
    public sealed class TemperanceSystem
    {
        public const string BlastId = "temperance_blast", ExecutionId = "temperance_execution";

        private readonly BattleSimulation sim;
        private BattleRules Rules { get { return sim.Rules; } }

        /// <summary>Temperance is coming (or here) this battle.</summary>
        public bool Coming { get; private set; }
        public bool Arrived { get; private set; }
        public float ArrivesAt { get; private set; } = -1f;
        private float startedAt, nextBlastAt;
        private bool watching;
        private readonly Dictionary<string, float> executions = new Dictionary<string, float>();

        internal TemperanceSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>Temperance arrives 'arriveAfter' seconds from now.</summary>
        public void Start(float arriveAfter)
        {
            sim.Recording(BattleCall.Number(BattleCallKind.StartTemperance, arriveAfter));
            try
            {
                Coming = true;
                Arrived = false;
                startedAt = sim.Now;
                ArrivesAt = sim.Now + Mathf.Max(0f, arriveAfter);
                EmitTimer(EventType.TemperanceTimer, null);
                if (watching) return;
                watching = true;
                sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx => MarkForExecution(ctx.Subject));
            }
            finally { sim.EndRecording(); }
        }

        /// <summary>CONVERGE REALITIES: Temperance comes 'seconds' sooner (not before now). Nothing once it is here.</summary>
        public void Hasten(Unit by, float seconds)
        {
            if (!Coming || Arrived || seconds <= 0f) return;
            ArrivesAt = Mathf.Max(sim.Now, ArrivesAt - seconds);
            EmitTimer(EventType.TemperanceTimer, by);
        }

        /// <summary>The share of max health below which damage gets a squad unit executed now (0 before Temperance arrives).</summary>
        public float ExecutionThreshold
        {
            get { return Arrived ? Mathf.Clamp01(Rules.Temperance.ExecuteThreshold + Rules.Temperance.ExecuteGrowth * (sim.Now - ArrivesAt)) : 0f; }
        }

        /// <summary>Is a beam already on its way to 'u'?</summary>
        public bool MarkedForExecution(Unit u) { return u != null && executions.ContainsKey(u.Id); }

        private void EmitTimer(EventType type, Unit by)
        {
            sim.Emit(type, by != null ? by.Id : null, null, new TemperanceInfo
            {
                StartedAt = startedAt, ArrivesAt = ArrivesAt, WarningSeconds = Rules.Temperance.WarningSeconds,
                ThresholdStart = Rules.Temperance.ExecuteThreshold, ThresholdPerSecond = Rules.Temperance.ExecuteGrowth,
            });
        }

        /// <summary>Every tick: its arrival, explosions and executions.</summary>
        internal void Tick()
        {
            if (!Coming || sim.Outcome != BattleOutcome.InProgress) return;
            float now = sim.Now;
            if (!Arrived)
            {
                if (now + 1e-4f < ArrivesAt) return;
                Arrived = true;
                ArrivesAt = now;
                nextBlastAt = now;
                EmitTimer(EventType.TemperanceArrived, null);
            }
            if (now + 1e-4f >= nextBlastAt)
            {
                nextBlastAt = now + Mathf.Max(BattleSimulation.TickLength, Rules.Temperance.BlastEvery);
                PlaceBlast();
            }
            if (executions.Count == 0) return;
            var due = new List<string>();
            foreach (var kv in executions) if (now + 1e-4f >= kv.Value) due.Add(kv.Key);
            foreach (var id in due) { executions.Remove(id); Execute(sim.GetUnit(id)); }
        }

        /// <summary>An explosion around a random living unit (any side), up to BlastSpread off it.</summary>
        private void PlaceBlast()
        {
            var alive = sim.State.Units.FindAll(u => u.IsAlive && !sim.IsVoided(u));
            if (alive.Count == 0) return;
            var rng = sim.Rng;
            var on = alive[rng.Next(alive.Count)];
            float angle = (float)rng.NextDouble() * Mathf.PI * 2f, off = (float)rng.NextDouble() * Rules.Temperance.BlastSpread;
            Vector3 at = on.Position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * off;
            at = sim.WalkablePointNear(at, on.Position);   // never off the map
            sim.PlaceWorldBlast(BlastId, sim.Terrain.OnGround(at), Rules.Temperance.BlastRadius, Rules.Temperance.BlastDelay,
                                Rules.Temperance.BlastDamage, Rules.Temperance.BlastStun);
        }

        /// <summary>Damage below the threshold marks a squad unit for execution (once: the beam that is coming is enough).</summary>
        private void MarkForExecution(Unit u)
        {
            if (!Arrived || u == null || !u.IsAlive || u.Health <= 0f || executions.ContainsKey(u.Id)) return;
            if (u.Team != Team.Player && u.HomeTeam != Team.Player) return;
            if (u.Health >= u.MaxHealth * ExecutionThreshold) return;
            executions[u.Id] = sim.Now + Rules.Temperance.ExecuteWindup;
            sim.Emit(EventType.TemperanceExecution, null, u.Id, new ExecutionInfo { At = sim.Now + Rules.Temperance.ExecuteWindup });
        }

        /// <summary>The beam lands: the unit dies, whatever it is doing (only out of the world, VOIDED, is it spared).</summary>
        private void Execute(Unit u)
        {
            if (u == null || !u.IsAlive || sim.IsVoided(u)) return;
            u.Statuses.RemoveAll(s => s.Has(StatusFlags.Unkillable));
            float amount = Mathf.Max(0f, u.Health);
            u.Health = 0f;
            u.LastAttackerId = null;
            u.LastHitAction = null;
            u.LastHitTag = ExecutionId;
            sim.Emit(EventType.Damage, null, u.Id, new DamageInfo { ActionId = ExecutionId, Amount = amount, Impact = ImpactType.Heavy, RemainingHealth = 0f });
        }
    }
}
