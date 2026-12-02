using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// BattleSimulation: the rules map objectives bring (their UnitDefinition's "Map objective rules"), for any unit that has them.
    ///   Changing sides   a Makina with MaxStrainRule.ChangeSides goes over to the squad at max strain (TickMakina: the
    ///                    Obliterator); an Unravel sends it back (UnravelUnit).
    ///   Proximity        the squad's units near a unit with a ProximityAction have that ability while they stay near it
    ///                    (the Obliterator's Overwrite).
    ///   Last stand       a unit with a LastStandAction casts it instead of dying, once (HoldsOn: Convergence's ANAMNESIS).
    ///   Storms           a unit with a StormRadius carries a storm: sight can't pass in or out of it (SimVisibility.Blocks),
    ///                    and squad and enemy units that die in it rise as its ReviveAs on the enemies' side. An Unravel
    ///                    blows it away for the Unravel's stun (Mnemonic Storm).
    ///   Fifth Notion     a beam strikes one enemy of the carrier's kind StrikeAfter seconds in and BROKEN ASCENSION is
    ///                    cast for it; whoever kills a unit it was cast for brings Temperance nearer and is struck in turn.
    /// </summary>
    public partial class BattleSimulation
    {
        // ------------------------------------------------------------------ changing sides

        /// <summary>
        /// 'u' goes over to 'to' (a Makina at max strain: MaxStrainRule.ChangeSides). On the squad's side the AI plays it; its
        /// own side is kept (Unit.SwayedFrom) for an Unravel to give back. Its walk, chase and queued orders go.
        /// </summary>
        public void ChangeSides(Unit u, Team to)
        {
            if (u == null || !u.IsAlive || u.Team == to) return;
            if (!u.SwayedFrom.HasValue) u.SwayedFrom = u.Team;
            else if (u.SwayedFrom.Value == to) u.SwayedFrom = null;   // back home
            u.Team = to;
            u.AIControlled = to == Team.Player;
            ClearChase(u);
            ClearQueued(u, null);
            queues.Remove(u.Id);
            Emit(EventType.TeamChanged, u.Id, null, u.Team);
        }

        // ------------------------------------------------------------------ abilities near a unit (Overwrite)

        private readonly HashSet<ActionDefinition> proximityActions = new HashSet<ActionDefinition>();

        /// <summary>
        /// Every tick: each squad unit the player orders has a unit's ProximityAction while it stands within ProximityRadius of
        /// a living one not on its side, and loses it once it doesn't (not while using it).
        /// </summary>
        private void TickProximityGrants()
        {
            foreach (var s in State.Units) if (s.Definition != null && s.Definition.ProximityAction != null) proximityActions.Add(s.Definition.ProximityAction);
            if (proximityActions.Count == 0) return;
            foreach (var u in State.Units)
            {
                if (u.Team != Team.Player || u.AIControlled) continue;
                foreach (var def in proximityActions)
                {
                    bool near = u.IsAlive && ProximitySource(u, def) != null;
                    bool has = u.Actions.Contains(def);
                    bool using_ = (u.ActiveAction != null && u.ActiveAction.Definition == def) || (u.Channel != null && u.Channel.Action.Definition == def);
                    if (near && !has) { u.Actions.Add(def); u.TemporaryActions.Add(def.Id); }
                    else if (!near && has && !using_) { u.Actions.Remove(def); u.TemporaryActions.Remove(def.Id); }
                }
            }
        }

        /// <summary>The nearest living unit whose ProximityAction is 'def', not on 'u''s side, within its ProximityRadius of 'u'.</summary>
        public Unit ProximitySource(Unit u, ActionDefinition def)
        {
            Unit best = null; float bestD = float.MaxValue;
            foreach (var s in State.Units)
            {
                if (!s.IsAlive || s == u || s.Team == u.Team || s.Definition == null || s.Definition.ProximityAction != def) continue;
                float d = FlatDistance(u.Position, s.Position);
                if (d <= s.Definition.ProximityRadius + 1e-3f && d < bestD) { best = s; bestD = d; }
            }
            return best;
        }

        /// <summary>The middle of the battlefield (the map's ground area), on the ground.</summary>
        public Vector3 MapCentre
        {
            get { var c = (Terrain.AreaMin + Terrain.AreaMax) * 0.5f; return Terrain.OnGround(new Vector3(c.x, 0f, c.y)); }
        }

        /// <summary>Raise 'u''s maximum health by 'health' (healing that much) and its maximum strain by 'strain', for the battle
        /// (BROKEN ASCENSION).</summary>
        public void GrowMaxima(Unit u, float health, float strain)
        {
            if (u == null || !u.IsAlive) return;
            u.MaxHealth += health; u.Health += health;
            u.MaxStrain += strain;
            Emit(EventType.MaximaChanged, u.Id, null, new MaximaInfo { MaxHealth = u.MaxHealth, MaxStrain = u.MaxStrain });
            if (health > 0f) Emit(EventType.Heal, u.Id, u.Id, health);
        }

        // ------------------------------------------------------------------ last stand (ANAMNESIS)

        /// <summary>A last stand is over (ANAMNESIS's channel ended): nothing holds 'u' up any more, and it dies.</summary>
        public void EndLastStand(Unit u)
        {
            if (u == null || !u.IsAlive) return;
            u.Statuses.RemoveAll(s => s.Has(StatusFlags.Unkillable));
            u.Health = 0f;
        }

        /// <summary>A killing blow on a unit with a LastStandAction it hasn't used: it holds at 1 health and casts it (once).</summary>
        private bool LastStand(Unit u)
        {
            var def = u.Definition != null ? u.Definition.LastStandAction : null;
            const string key = "last_stand";
            if (def == null || u.SpentOnce.Contains(key)) return false;
            u.SpentOnce.Add(key);
            BackToOne(u);
            ForceAction(u, def, u.Id);
            return true;
        }

        // ------------------------------------------------------------------ storms (Mnemonic Storm)

        /// <summary>Is 'u''s storm up (it has one, is alive, and no Unravel has blown it away)?</summary>
        public bool StormUp(Unit u)
        {
            return u != null && u.IsAlive && u.Definition != null && u.Definition.StormRadius > 0f && Now >= u.StormDownUntil;
        }

        /// <summary>The storm 'p' stands in (null: none).</summary>
        public Unit StormAt(Vector3 p)
        {
            foreach (var s in State.Units)
                if (StormUp(s) && FlatDistance(p, s.Position) <= s.Definition.StormRadius) return s;
            return null;
        }

        /// <summary>Does a storm stand between 'a' and 'b': one is in it and the other isn't, or the line between them crosses it?</summary>
        public bool StormSeparates(Vector3 a, Vector3 b)
        {
            foreach (var s in State.Units)
            {
                if (!StormUp(s)) continue;
                float r = s.Definition.StormRadius;
                bool inA = FlatDistance(a, s.Position) <= r, inB = FlatDistance(b, s.Position) <= r;
                if (inA != inB) return true;
                if (!inA && FlatSegmentDistance(s.Position, a, b) < r) return true;
            }
            return false;
        }

        private static float FlatSegmentDistance(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector2 P = new Vector2(p.x, p.z), A = new Vector2(a.x, a.z), B = new Vector2(b.x, b.z), ab = B - A;
            float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(P - A, ab) / ab.sqrMagnitude) : 0f;
            return Vector2.Distance(P, A + ab * t);
        }

        /// <summary>A squad or enemy unit that died in a storm rises on the enemies' side as the storm's ReviveAs, with its
        /// ReviveShare of the fallen unit's maximum health and strain. Map objectives, Makina, neutral units and those that
        /// CannotBeRevived stay down.</summary>
        private void RiseInStorm(Unit dead)
        {
            var def = dead.Definition;
            if (def == null || def.CannotBeRevived || dead.IsMapObjective || dead.IsMakina) return;
            if (dead.Team == Team.Rogue && !dead.HomeTeam.HasValue) return;
            var storm = StormAt(dead.Position);
            if (storm == null || storm.Definition.ReviveAs == null) return;
            float share = storm.Definition.ReviveShare;
            float health = Mathf.Max(1f, dead.MaxHealth * share), strain = Mathf.Max(1f, dead.MaxStrain * share);
            SpawnUnit(storm.Definition.ReviveAs, Team.Enemy, dead.Position, null, null, null, w =>
            {
                w.MaxHealth = health; w.Health = health;
                w.MaxStrain = strain; w.Strain = 0f;
            });
            EmitFx(storm, dead, "storm_rise", null, dead.Position, 1.5f);
        }

        /// <summary>An Unravel blows 'u''s storm away for 'seconds' (the Unravel's stun); it reforms after (TickStorms tells).</summary>
        private void BlowStormAway(Unit u, float seconds)
        {
            if (u == null || u.Definition == null || u.Definition.StormRadius <= 0f || seconds <= 0f) return;
            u.StormDownUntil = Now + seconds;
        }

        private readonly Dictionary<string, bool> stormShown = new Dictionary<string, bool>();   // what StormChanged last said of each storm

        /// <summary>Every tick: announce each storm that came up (a newcomer's), was blown away, reformed, or went with its unit.</summary>
        private void TickStorms()
        {
            foreach (var u in State.Units)
            {
                if (u.Definition == null || u.Definition.StormRadius <= 0f) continue;
                bool up = StormUp(u), shown;
                bool known = stormShown.TryGetValue(u.Id, out shown);
                if (known ? shown == up : !up) { stormShown[u.Id] = up; continue; }
                stormShown[u.Id] = up;
                Emit(EventType.StormChanged, u.Id, null, new StormInfo { Radius = u.Definition.StormRadius, Active = up });
            }
        }

        // ------------------------------------------------------------------ Fifth Notion (BROKEN ASCENSION)

        private UnitDefinition fifthCarrier;
        private ActionDefinition ascension;
        private float fifthStrikeAt = -1f, fifthHasten;
        private readonly HashSet<string> ascended = new HashSet<string>();   // units BROKEN ASCENSION was cast for (winding up or ascended)

        /// <summary>The BROKEN ASCENSION in this battle (null: no Fifth Notion), for the views to know it by.</summary>
        public ActionDefinition Ascension { get { return ascension; } }

        /// <summary>
        /// Fifth Notion: 'strikeAfter' seconds from now a beam strikes one of the enemies of 'carrier''s kind (the first one on
        /// the field, if none is yet) and 'ascensionDef' is cast for it. Whenever a unit it was cast for dies, Temperance comes
        /// 'hastenSeconds' sooner and the unit that killed it is struck in turn.
        /// </summary>
        public void StartFifthNotion(UnitDefinition carrier, ActionDefinition ascensionDef, float strikeAfter, float hastenSeconds)
        {
            Recording(BattleCall.FifthNotion(carrier, ascensionDef, strikeAfter, hastenSeconds));
            try
            {
            if (carrier == null || ascensionDef == null) return;
            fifthCarrier = carrier;
            ascension = ascensionDef;
            fifthStrikeAt = Now + Mathf.Max(0f, strikeAfter);
            fifthHasten = hastenSeconds;
            AttachBehavior(ascensionDef);
            if (!State.ExtraActions.Contains(ascensionDef)) State.ExtraActions.Add(ascensionDef);   // for the views
            Triggers.Subscribe(TriggerType.Killed, ctx => AscensionPasses(ctx.Subject, ctx.Other));
            }
            finally { EndRecording(); }
        }

        private void TickFifthNotion()
        {
            if (fifthStrikeAt < 0f || Now + 1e-4f < fifthStrikeAt) return;
            var picks = State.Units.Where(u => u.IsAlive && u.Team == Team.Enemy && u.Definition == fifthCarrier && u.GetState<DropState>() == null).ToList();
            if (picks.Count == 0) return;   // none on the field yet: the first that lands
            fifthStrikeAt = -1f;
            BeginBrokenAscension(picks[rng.Next(picks.Count)]);
        }

        /// <summary>The beam strikes 'u' and BROKEN ASCENSION is cast for it now, whatever it was doing (one already ascended
        /// keeps what it has).</summary>
        public void BeginBrokenAscension(Unit u)
        {
            if (u == null || !u.IsAlive || ascension == null) return;
            ascended.Add(u.Id);
            if (u.SpentOnce.Contains(BrokenAscensionBehavior.StatusId)) return;
            ForceAction(u, ascension, u.Id);
            float at = u.ActiveAction != null && u.ActiveAction.Definition == ascension ? u.ActiveAction.ResolveAt : Now;
            Emit(EventType.SkyBeam, null, u.Id, new ExecutionInfo { At = at });
        }

        private void AscensionPasses(Unit dead, Unit killer)
        {
            if (dead == null || !ascended.Remove(dead.Id)) return;
            Temperance.Hasten(null, fifthHasten);
            if (killer != null && killer.IsAlive && killer != dead) BeginBrokenAscension(killer);
        }
    }
}
