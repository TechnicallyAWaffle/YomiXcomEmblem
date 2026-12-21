using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// A side's shared calls (Coordination: BasicEnemyAI.SquadValue), looked at again every RefreshSeconds:
    ///   FocusId:    the enemy it is closest to taking down (least health left, dodge counted against it, a stun for it);
    ///   PriorityId: an enemy casting an area attack (winding up, channelling or charging one), the one landing soonest;
    ///   claims:     which attack slot round which target each of its brawlers has taken (Claim). A claim lapses when
    ///               its brawler stops renewing it (ClaimSeconds), or when either of them falls.
    /// Its units still choose for themselves: the calls only weigh in, as much as each unit's Coordination says.
    /// </summary>
    public class Squad
    {
        public const float RefreshSeconds = 0.5f, ClaimSeconds = 1.5f;

        public Team Team;
        public string FocusId, PriorityId;
        private int window = int.MinValue;

        private struct SlotClaim { public string TargetId; public float Angle, Until; }
        private readonly Dictionary<string, SlotClaim> claims = new Dictionary<string, SlotClaim>();

        internal void Refresh(BattleSimulation sim, Unit viewer)
        {
            int w = Mathf.FloorToInt(sim.Now / RefreshSeconds + 1e-4f);
            if (w == window) return;
            window = w;
            FocusId = null; PriorityId = null;
            float weakest = float.MaxValue, soonest = float.MaxValue;
            foreach (var e in sim.EnemiesOf(viewer))
            {
                float left = e.Health * (1f + e.UnstunnedDodge()) * (e.Phase == UnitPhase.Stunned ? 0.6f : 1f);
                if (left < weakest) { weakest = left; FocusId = e.Id; }
                var act = e.ActiveAction;
                var def = act != null ? act.Definition : null;
                if (def == null || def.Shape == AreaShape.None || (def.Damage <= 0f && def.StunDuration <= 0f)) continue;
                if (e.Phase != UnitPhase.Windup && e.Phase != UnitPhase.Channeling && e.Phase != UnitPhase.Charging) continue;
                float lands = e.Phase == UnitPhase.Windup ? act.ResolveAt : sim.NextFreeAt(e);
                if (lands < soonest) { soonest = lands; PriorityId = e.Id; }
            }
            var gone = new List<string>();
            foreach (var kv in claims)
            {
                var u = sim.GetUnit(kv.Key);
                var t = sim.GetUnit(kv.Value.TargetId);
                if (kv.Value.Until < sim.Now || u == null || !u.IsAlive || t == null || !t.IsAlive) gone.Add(kv.Key);
            }
            foreach (var id in gone) claims.Remove(id);
        }

        /// <summary>How many of its brawlers other than 'unit' hold a slot round 'target'.</summary>
        public int SlotsTaken(BattleSimulation sim, Unit unit, Unit target)
        {
            int n = 0;
            foreach (var kv in claims)
                if (kv.Key != unit.Id && kv.Value.TargetId == target.Id && kv.Value.Until >= sim.Now) n++;
            return n;
        }

        /// <summary>
        /// 'unit' takes (or keeps) one of 'count' slots evenly round 'target': its own if it has one there, else the free one
        /// nearest the side it comes from, the ring turned to the first claim's angle. 'angle' is where the slot is (radians,
        /// from the target). False if every slot is taken.
        /// </summary>
        public bool Claim(BattleSimulation sim, Unit unit, Unit target, int count, out float angle)
        {
            SlotClaim mine;
            Vector3 from = unit.Position - target.Position;
            float own = Mathf.Atan2(from.z, from.x);
            if (claims.TryGetValue(unit.Id, out mine) && mine.TargetId == target.Id)
            {
                angle = mine.Angle;
                mine.Until = sim.Now + ClaimSeconds;
                claims[unit.Id] = mine;
                return true;
            }
            var taken = new List<float>();
            foreach (var kv in claims)
                if (kv.Key != unit.Id && kv.Value.TargetId == target.Id && kv.Value.Until >= sim.Now) taken.Add(kv.Value.Angle);
            angle = own;
            if (taken.Count >= count) return false;
            float step = 2f * Mathf.PI / Mathf.Max(1, count);
            float base0 = taken.Count > 0 ? taken[0] : own;
            float best = float.MaxValue;
            for (int k = 0; k < count; k++)
            {
                float a = base0 + k * step;
                bool free = true;
                foreach (var t in taken) if (Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, t * Mathf.Rad2Deg)) < step * Mathf.Rad2Deg * 0.5f) { free = false; break; }
                if (!free) continue;
                float off = Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, own * Mathf.Rad2Deg));
                if (off < best) { best = off; angle = a; }
            }
            if (best == float.MaxValue) return false;
            claims[unit.Id] = new SlotClaim { TargetId = target.Id, Angle = angle, Until = sim.Now + ClaimSeconds };
            return true;
        }
    }

    /// <summary>A battle's squads, one per side (BattleSimulation.Memory).</summary>
    public class SquadBook
    {
        private readonly Dictionary<Team, Squad> squads = new Dictionary<Team, Squad>();

        /// <summary>'unit''s side's squad, its calls current.</summary>
        public static Squad Of(BattleSimulation sim, Unit unit)
        {
            var book = sim.Memory<SquadBook>();
            Squad squad;
            if (!book.squads.TryGetValue(unit.Team, out squad)) book.squads[unit.Team] = squad = new Squad { Team = unit.Team };
            squad.Refresh(sim, unit);
            return squad;
        }
    }
}
