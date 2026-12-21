using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The AI's shared picture of the field (one per battle: BattleSimulation.Memory), so units scoring spots don't each
    /// redo the same sight lines. It is rebuilt every RefreshSeconds: at the first look in each window it notes where every
    /// unit is (Snapshot), and from then on answers from that note:
    ///   sight:   who can see a spot and whom a unit standing there could see (Sees / SeenBy), worked out once per 10cm cell
    ///            (from the first point asked in it: cover edges matter), per body shape and per enemy, the first time anyone asks;
    ///   threats: every ready enemy area attack against each side (AreaThreats).
    /// What it answers lags the battle by up to RefreshSeconds (a unit walks about a metre in that). Only the AI asks it,
    /// in the order its decisions come, so a fork that replays the battle (which makes its own map) gets the same answers.
    /// </summary>
    public class TacticalMap
    {
        public const float CellSize = 0.1f, LevelHeight = 0.25f;
        /// <summary>How long one picture of the field is used before it is taken again (seconds).</summary>
        public const float RefreshSeconds = 0.25f;

        /// <summary>A ready enemy area attack: from where, how far its circle (or line) reaches, how wide it is, and when it
        /// could land at the soonest (its user free, then its windup: LandsAt).</summary>
        public struct AreaThreat { public Unit Source; public ActionDefinition Definition; public Vector3 From; public float Reach, Radius, LandsAt; }

        private BattleSimulation sim;
        private int window = int.MinValue;
        private readonly Dictionary<string, Unit> snapshot = new Dictionary<string, Unit>();
        private readonly Dictionary<Team, List<AreaThreat>> threats = new Dictionary<Team, List<AreaThreat>>();
        // Sight from a cell (as a unit of one shape stands there) to one enemy, and back: 1 = no, 2 = yes, 0 = not worked out.
        private readonly Dictionary<long, Dictionary<string, byte>> sees = new Dictionary<long, Dictionary<string, byte>>();
        private readonly Dictionary<long, Dictionary<string, byte>> seenBy = new Dictionary<long, Dictionary<string, byte>>();

        /// <summary>The battle's map, current (taken again if its window has passed).</summary>
        public static TacticalMap Of(BattleSimulation sim)
        {
            var map = sim.Memory<TacticalMap>();
            map.Refresh(sim);
            return map;
        }

        private void Refresh(BattleSimulation s)
        {
            int w = Mathf.FloorToInt(s.Now / RefreshSeconds + 1e-4f);
            if (sim == s && w == window) return;
            sim = s; window = w;
            snapshot.Clear(); threats.Clear(); sees.Clear(); seenBy.Clear();
            foreach (var u in s.State.Units) if (u.IsAlive) snapshot[u.Id] = u.Snapshot();
        }

        /// <summary>Where 'u' stood when this picture was taken (itself if it wasn't there then).</summary>
        public Unit Noted(Unit u)
        {
            Unit n;
            return u != null && snapshot.TryGetValue(u.Id, out n) ? n : u;
        }

        /// <summary>Could 'unit', standing at 'p', see 'enemy' (as it stood)?</summary>
        public bool Sees(Unit unit, Vector3 p, Unit enemy) { return Sight(sees, unit, p, enemy, true); }

        /// <summary>Could 'enemy' (as it stood) see 'unit' standing at 'p'?</summary>
        public bool SeenBy(Unit unit, Vector3 p, Unit enemy) { return Sight(seenBy, unit, p, enemy, false); }

        private bool Sight(Dictionary<long, Dictionary<string, byte>> table, Unit unit, Vector3 p, Unit enemy, bool fromCell)
        {
            long key = Key(unit, p);
            Dictionary<string, byte> row;
            if (!table.TryGetValue(key, out row)) table[key] = row = new Dictionary<string, byte>();
            byte known;
            if (row.TryGetValue(enemy.Id, out known)) return known == 2;
            var at = unit.Snapshot();
            at.Position = p;
            var other = Noted(enemy);
            bool yes = fromCell ? sim.Visibility.HasLineOfSight(at, other) : sim.Visibility.HasLineOfSight(other, at);
            row[enemy.Id] = yes ? (byte)2 : (byte)1;
            return yes;
        }

        /// <summary>A cell, a height level and a body shape (eye height, body height, radius in quarter metres) in one key.</summary>
        private static long Key(Unit unit, Vector3 p)
        {
            long x = Mathf.FloorToInt(p.x / CellSize) & 0xFFFF, z = Mathf.FloorToInt(p.z / CellSize) & 0xFFFF, y = Mathf.FloorToInt(p.y / LevelHeight) & 0xFF;   // 6.5km across, 64m up
            long shape = (Mathf.RoundToInt(unit.EyeHeight * 4f) & 0x3F) | ((long)(Mathf.RoundToInt(unit.BodyHeight * 4f) & 0x3F) << 6) | ((long)(Mathf.RoundToInt(unit.BodyRadius * 4f) & 0x3F) << 12);
            return x | (z << 16) | (y << 32) | (shape << 40);
        }

        /// <summary>Every ready area attack the enemies of 'viewer''s side have (dealing damage or a stun; not always-on ones), worked out
        /// once per picture: from where its user stood, its reach, its width (a line's half width, a cone's half radius) and
        /// when it could land at the soonest.</summary>
        public List<AreaThreat> AreaThreats(Unit viewer)
        {
            List<AreaThreat> list;
            if (threats.TryGetValue(viewer.Team, out list)) return list;
            threats[viewer.Team] = list = new List<AreaThreat>();
            string why;
            foreach (var e in sim.EnemiesOf(viewer))
            {
                foreach (var def in e.Actions)
                {
                    if (def == null || def.InnatePassive || def.Shape == AreaShape.None || (def.Damage <= 0f && def.StunDuration <= 0f)) continue;
                    if (!sim.CanAfford(e, def, out why)) continue;
                    float radius = def.Shape == AreaShape.Line ? def.LineWidth * 0.5f : def.Shape == AreaShape.Cone ? e.ActionStat(def, ActionStat.AreaRadius) * 0.5f : e.ActionStat(def, ActionStat.AreaRadius);
                    if (radius <= 0f) continue;
                    float range = def.Targeting == TargetType.Self ? 0f : e.ActionStat(def, ActionStat.Range);
                    float free = Mathf.Max(sim.Now, sim.NextFreeAt(e));
                    list.Add(new AreaThreat { Source = e, Definition = def, From = e.Position, Reach = range + radius, Radius = radius, LandsAt = free + sim.LandsIn(e, def) });
                }
            }
            return list;
        }
    }
}
