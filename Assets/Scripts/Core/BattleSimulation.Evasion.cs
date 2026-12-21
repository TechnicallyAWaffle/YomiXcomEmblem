using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Something about to hit wherever a unit is standing, that it could get out of: an area attack winding up (or a blast
    /// about to go off) with the unit inside it, or a projectile flying its way. Catches says whether a spot is still in
    /// it, so an AI can look for a way out (BasicEnemyAI.Evade); LandsAt is when it hits (for a projectile, when it would
    /// reach the unit flying on as it is).
    /// </summary>
    public class Hazard
    {
        public string Id;
        public bool IsProjectile;
        public Unit Source;
        public ActionDefinition Definition;
        public float LandsAt;
        public Vector3 Point;   // where it comes down: an area's centre, a projectile's place now, the unit aimed at
        public bool IsArea;     // a circle (or blast) on the ground, not something aimed or flying at the unit
        /// <summary>A zone on the ground that hurts whoever stays in it (an anchored aura): it is on them from the moment they are
        /// inside (LandsAt is now) until EndsAt. Only units whose AI Tactics have HazardAwareness notice these.</summary>
        public bool IsLingering;
        public float EndsAt;            // when it is over: LandsAt for an attack or a projectile, the zone's end for a lingering one
        public float DamagePerSecond;   // a lingering zone's damage to whoever is in it
        internal System.Func<Vector3, Unit, bool> catches;

        /// <summary>Would 'u' standing at 'p' be caught?</summary>
        public bool Catches(Vector3 p, Unit u) { return catches(p, u); }
    }

    /// <summary>
    /// BattleSimulation: enemies noticing hazards and getting out of the way. An enemy-team unit played by the AI looks for
    /// hazards (Hazards) each time it is ready to act and every EvasionCheckSeconds while it walks. Each new one takes it a
    /// moment to react to: its ReactionSpeed times a roll (x0.5-1.5 for an area, x1-2 for a projectile). Once that has
    /// passed, if it is still inside, it is woken (if only walking or waiting) and its AI decides how to get out
    /// (IHazardEvader). The rolls are a hash of the unit and the hazard: they leave the battle's random numbers alone.
    /// A player unit walking on the player's orders looks out the same way (WatchesWalk), with the same rolls; once one comes
    /// due its walk stops and it is the player's to order again (StopWalkForDanger).
    /// </summary>
    public partial class BattleSimulation
    {

        private class Noticed { public float NoticedAt, ReactAt; public bool Answered; }
        // Per unit: the hazards it has noticed (by Hazard.Id), when it reacts to each, and whether its AI has answered it.
        private readonly Dictionary<string, Dictionary<string, Noticed>> noticed = new Dictionary<string, Dictionary<string, Noticed>>();
        private readonly Dictionary<string, float> nextHazardCheck = new Dictionary<string, float>();

        /// <summary>Does this unit look out for hazards? Enemy-team units the AI plays (not Maddened: MADNESS doesn't care).</summary>
        public bool Evades(Unit u)
        {
            return u != null && u.IsAlive && u.Team != Team.Player && !u.PlayerOrdered && !u.IsMaddened && !u.IsMakina;
        }

        /// <summary>
        /// Does this player unit look out for hazards now? While it walks on the player's orders (not VOIDED: nothing reaches
        /// it there, as on a Void Move). It notices them as an enemy does, and once its reaction time is up its walk stops,
        /// its plan is dropped and it is the player's to order again (TickEvasion).
        /// </summary>
        public bool WatchesWalk(Unit u)
        {
            return u != null && u.IsAlive && u.PlayerOrdered && !u.IsMakina && u.Phase == UnitPhase.Moving && !IsVoided(u);
        }

        /// <summary>Does 'u' look out for hazards now (Evades, WatchesWalk)?</summary>
        private bool Notices(Unit u) { return Evades(u) || WatchesWalk(u); }

        /// <summary>Seconds it takes 'u' to react to a hazard, before the roll: its ReactionSpeed, as statuses change it
        /// (StatId.ReactionSpeed: a Transcended walk's 0).</summary>
        public float ReactionSecondsOf(Unit u) { return Mathf.Max(0f, u.Stat(StatId.ReactionSpeed, u.ReactionSpeed)); }

        /// <summary>Every hazard from 'u''s enemies that would catch it where it stands now.</summary>
        public List<Hazard> Hazards(Unit u) { return CollectHazards(u, false); }

        /// <summary>
        /// Every hazard from 'u''s enemies, wherever it would catch: what an AI weighs before it goes somewhere (is the spot
        /// it picks, or its target, inside one?). Ask Catches for a spot. A projectile's LandsAt is when it passes nearest
        /// to where 'u' stands now.
        /// </summary>
        public List<Hazard> HazardsAgainst(Unit u) { return CollectHazards(u, true); }

        /// <summary>The hazards against 'u': all of them, or only those catching it where it stands ('all' false).</summary>
        private List<Hazard> CollectHazards(Unit u, bool all)
        {
            var list = new List<Hazard>();
            foreach (var other in State.Units)
                if (other.IsAlive && other.LandingAction != null) AddAreaHazard(list, u, other.LandingAction, all);
            foreach (var f in freeActions) AddAreaHazard(list, u, f, all);
            foreach (var b in blasts)
            {
                if (b.At <= Now || (!b.World && (b.Source == null || b.Source.Team == u.Team))) continue;   // a world blast (Temperance's) is everyone's
                var blast = b;
                var h = new Hazard { Id = b.Id, Source = b.Source, Definition = b.Definition, LandsAt = b.At, EndsAt = b.At, Point = b.Center, IsArea = true,
                    catches = (p, who) => Flat(p, blast.Center) <= blast.Radius + who.BodyRadius };
                if (all || h.Catches(u.Position, u)) list.Add(h);
            }
            foreach (var p in Projectiles.Flying) AddProjectileHazard(list, u, p, all);
            if (u.PlayerOrdered)   // the player's units also see the attacks winding up on them (enemies meet those as hits: AlertTarget)
            {
                foreach (var other in State.Units)
                    if (other.IsAlive && other.Phase == UnitPhase.Windup) AddTargetedHazard(list, u, other.ActiveAction);
                foreach (var f in freeActions) AddTargetedHazard(list, u, f);
            }
            if (Evades(u) && AITactics.Of(u).HazardAwareness > 0f)   // zones that hurt: only an AI with an eye for them
                foreach (var a in auras) AddZoneHazard(list, u, a, all);
            return list;
        }

        /// <summary>
        /// A zone on the ground (an anchored aura) of u's enemies that hurts u while it stays inside: it deals damage or strain, or
        /// puts a status on u. Domes that move with their unit aren't: fighting that unit up close means standing in its dome.
        /// </summary>
        private void AddZoneHazard(List<Hazard> list, Unit u, Aura a, bool all)
        {
            if (!a.Anchored || a.Source == null || a.Source.Team == u.Team || a.EndsAt <= Now) return;
            var def = a.Definition;
            bool hurts = def.AuraDamagePerSecond > 0f || def.AuraStrainPerSecond > 0f;
            if (!hurts && def.AuraStatuses != null)
                foreach (var spec in def.AuraStatuses)
                    if (spec != null && spec.AppliesToUnit(a.Source, u)) { hurts = true; break; }
            if (!hurts) return;
            float radius = a.Source.ActionStat(def, ActionStat.AreaRadius), height = def.AreaHeight;
            Vector3 center = a.Center;
            float dps = def.AuraDamagePerSecond > 0f ? a.Source.ActionStat(def, ActionStat.Damage, AuraDamageNow(a)) * a.Source.DamageDealtMult() : 0f;
            var h = new Hazard { Id = a.Id, Source = a.Source, Definition = def, LandsAt = Now, EndsAt = a.EndsAt, Point = center, IsArea = true, IsLingering = true, DamagePerSecond = dps,
                catches = (p, who) => InDome(center, radius, height, p, who.BodyRadius, who.BodyHeight) };
            if (all || h.Catches(u.Position, u)) list.Add(h);
        }

        /// <summary>An enemy's attack winding up on 'u' itself: it follows 'u' wherever it goes, so it catches it anywhere until it
        /// lands (or is cut short).</summary>
        private void AddTargetedHazard(List<Hazard> list, Unit u, ActionInstance a)
        {
            if (a == null || a.Actor == null || a.Actor.Team == u.Team || a.TargetUnitId != u.Id || a.ResolveAt <= Now) return;
            if (a.Definition.NoWalkReaction) return;   // comes too often to stop for (ActionDefinition.NoWalkReaction)
            if (a.Stat(ActionStat.Damage) <= 0f && a.Definition.StunDuration <= 0f) return;   // not an attack
            list.Add(new Hazard { Id = "aim_" + a.Actor.Id + "_" + a.StartedAt.ToString("0.000") + "_" + a.Definition.Id, Source = a.Actor, Definition = a.Definition,
                LandsAt = a.ResolveAt, EndsAt = a.ResolveAt, Point = u.Position, catches = (p, who) => true });
        }

        /// <summary>An enemy started winding up an attack on 'target': a player unit walking sees it at once and rolls its
        /// reaction time now, not at its next look.</summary>
        internal void NoticeAimedAt(string targetId)
        {
            var t = GetUnit(targetId);
            if (WatchesWalk(t)) NoticeHazards(t);
        }

        /// <summary>An area attack winding up that would catch 'u' (not one aimed at 'u' itself: that follows it wherever it goes,
        /// so it is met as a hit on it instead: BasicEnemyAI.React).</summary>
        private void AddAreaHazard(List<Hazard> list, Unit u, ActionInstance a, bool all)
        {
            var def = a.Definition;
            if (a.Actor == null || a.Actor.Team == u.Team || def.Shape == AreaShape.None || a.ResolveAt <= Now) return;
            if (a.TargetUnitId == u.Id || !a.Behavior.RollsToHit(def)) return;
            if (a.Stat(ActionStat.Damage) <= 0f && def.StunDuration <= 0f) return;
            var aimed = GetUnit(a.TargetUnitId);
            Vector3 at = def.Targeting != TargetType.Position && aimed != null ? aimed.Position : a.TargetPos;   // as IncomingTargets lays it out
            var actor = a.Actor;
            var h = new Hazard { Id = "act_" + actor.Id + "_" + a.StartedAt.ToString("0.000"), Source = actor, Definition = def, LandsAt = a.ResolveAt, EndsAt = a.ResolveAt, Point = at, IsArea = true,
                catches = (p, who) => AreaCatches(actor, def, at, p, who.BodyRadius, who.BodyHeight) };
            if (all || h.Catches(u.Position, u)) list.Add(h);
        }

        /// <summary>A projectile that, flying straight on as it is, would touch 'u' before it falls apart ('all': any of 'u''s enemies'
        /// projectiles, timed for when it passes nearest to where 'u' stands).</summary>
        private void AddProjectileHazard(List<Hazard> list, Unit u, Projectile pr, bool all)
        {
            if (pr.Owner == null || pr.Owner.Team == u.Team || pr.Speed <= 0f) return;
            Vector3 from = pr.Position, dir = pr.Direction.normalized;
            float reach = pr.Speed * Mathf.Max(0f, pr.Spec.Lifetime - (Now - pr.Born));
            float radius = pr.Spec.HitRadius;
            float speed = pr.Speed;
            System.Func<Vector3, Unit, float> along = (p, who) =>
            {
                Vector3 mid = p + Vector3.up * (who.BodyHeight * 0.5f);
                float t = Mathf.Clamp(Vector3.Dot(mid - from, dir), 0f, reach);
                Vector3 q = from + dir * t;
                // Touching the body (a capsule-ish column from its feet to its head): see Touching.
                float dx = q.x - p.x, dz = q.z - p.z;
                float dy = q.y < p.y ? p.y - q.y : q.y > p.y + who.BodyHeight ? q.y - p.y - who.BodyHeight : 0f;
                float r = radius + who.BodyRadius;
                return dx * dx + dz * dz + dy * dy <= r * r && Vector3.Dot(mid - from, dir) > -r ? t : -1f;
            };
            float hitAt = along(u.Position, u);
            if (hitAt < 0f)
            {
                if (!all) return;
                hitAt = Mathf.Clamp(Vector3.Dot(u.Position + Vector3.up * (u.BodyHeight * 0.5f) - from, dir), 0f, reach);
            }
            list.Add(new Hazard { Id = "proj_" + pr.Path.Id, IsProjectile = true, Source = pr.Owner, Definition = pr.Definition, LandsAt = Now + hitAt / speed, EndsAt = Now + hitAt / speed, Point = pr.Position,
                catches = (p, who) => along(p, who) >= 0f });
        }

        /// <summary>
        /// The hazards 'u' has reacted to (its reaction time is up) that would still catch it where it stands and haven't
        /// landed yet: what it should get out of now. Empty if it doesn't evade.
        /// </summary>
        public List<Hazard> DueHazards(Unit u)
        {
            var due = new List<Hazard>();
            Dictionary<string, Noticed> seen;
            if (!Notices(u) || !noticed.TryGetValue(u.Id, out seen) || seen.Count == 0) return due;
            foreach (var h in Hazards(u))
            {
                Noticed n;
                if (seen.TryGetValue(h.Id, out n) && n.ReactAt <= Now + 1e-4f) due.Add(h);
            }
            return due;
        }

        /// <summary>The AI has been asked about 'u''s due hazards: it isn't woken for them again (it is asked again whenever it is
        /// next ready, and gets out of what is still on it then).</summary>
        private void AnswerHazards(Unit u)
        {
            Dictionary<string, Noticed> seen;
            if (!noticed.TryGetValue(u.Id, out seen)) return;
            foreach (var n in seen.Values) if (n.ReactAt <= Now + 1e-4f) n.Answered = true;
        }

        /// <summary>'u' looks around: each hazard on it that it hasn't seen yet gets its reaction time. Ones that are over are forgotten.</summary>
        private void NoticeHazards(Unit u)
        {
            if (!Notices(u)) return;
            var now = Hazards(u);
            Dictionary<string, Noticed> seen;
            if (!noticed.TryGetValue(u.Id, out seen)) noticed[u.Id] = seen = new Dictionary<string, Noticed>();
            var live = new HashSet<string>();
            foreach (var h in now)
            {
                live.Add(h.Id);
                if (seen.ContainsKey(h.Id)) continue;
                float lo = h.IsProjectile ? Rules.ProjectileReactionMin : Rules.AreaReactionMin, hi = h.IsProjectile ? Rules.ProjectileReactionMax : Rules.AreaReactionMax;
                seen[h.Id] = new Noticed { NoticedAt = Now, ReactAt = Now + ReactionSecondsOf(u) * Mathf.Lerp(lo, hi, HashRoll(u.Id, h.Id)) };
            }
            // Forget what no longer threatens it (landed, gone, or it is out of it), so a later one is noticed afresh.
            var stale = new List<string>();
            foreach (var id in seen.Keys) if (!live.Contains(id)) stale.Add(id);
            foreach (var id in stale) seen.Remove(id);
        }

        /// <summary>
        /// Each tick: walking enemies look around every EvasionCheckSeconds; and any whose reaction to a hazard still on it
        /// comes due, unanswered, is woken (if it is only walking or waiting) so its AI gets it out of the way.
        /// </summary>
        private void TickEvasion()
        {
            foreach (var u in State.Units)
            {
                bool watches = WatchesWalk(u);
                if (!watches && !Evades(u)) { nextHazardCheck.Remove(u.Id); continue; }
                if (u.Phase == UnitPhase.Moving)
                {
                    float next;
                    if (!nextHazardCheck.TryGetValue(u.Id, out next) || Now + 1e-4f >= next)
                    {
                        nextHazardCheck[u.Id] = Now + Rules.EvasionCheckSeconds;
                        NoticeHazards(u);
                    }
                }
                else nextHazardCheck.Remove(u.Id);   // the next walk looks around at once

                Dictionary<string, Noticed> seen;
                if (!noticed.TryGetValue(u.Id, out seen) || seen.Count == 0) continue;
                bool wake = false;
                foreach (var n in seen.Values) if (!n.Answered && n.ReactAt <= Now + 1e-4f) { wake = true; break; }
                if (!wake || DueHazards(u).Count == 0) continue;
                if (watches) { if (!u.IsJumping && !IsGliding(u)) StopWalkForDanger(u); continue; }
                if (u.Phase == UnitPhase.Recovery && u.Waiting) EndRecoveryNow(u);
                else if (u.Phase == UnitPhase.Moving && !u.IsJumping && !IsGliding(u)) EndMove(u);
            }
        }

        /// <summary>
        /// A player unit's reaction to a hazard on it came due mid-walk: the walk stops where it is, its plan is dropped, and it
        /// is ready for the player's orders. The hazards it reacted to don't stop it again (a walk out of them goes on).
        /// </summary>
        private void StopWalkForDanger(Unit u)
        {
            EmitDangerReaction(u);   // before the walk ends: the views film the reaction from its window's start (ShowcaseCamera)
            AnswerHazards(u);
            Plans.Drop(u.Id);
            EndMove(u);
        }

        /// <summary>What 'u' stopped for: of the due hazards it has just reacted to (not answered before), the one landing
        /// soonest (where it comes down, its source, and when 'u' saw it).</summary>
        private void EmitDangerReaction(Unit u)
        {
            Dictionary<string, Noticed> seen;
            if (!noticed.TryGetValue(u.Id, out seen)) return;
            Hazard first = null;
            Noticed n;
            foreach (var h in DueHazards(u))
                if (seen.TryGetValue(h.Id, out n) && !n.Answered && n.ReactAt <= Now + 1e-4f && (first == null || h.LandsAt < first.LandsAt)) first = h;
            if (first == null) return;
            float at = seen[first.Id].NoticedAt;
            Emit(EventType.DangerReaction, u.Id, first.Source != null ? first.Source.Id : null, new DangerReactionInfo
            {
                NoticedAt = at, Point = first.Point, Area = first.IsArea, ActionId = first.Definition != null ? first.Definition.Id : null,
            });
        }

        /// <summary>A unit about to decide (ready after an action) looks around first, then its AI may get it out of the way.</summary>
        private UnitCommand EvadeHazards(Unit u, IUnitAI ai)
        {
            if (!Evades(u)) return null;
            NoticeHazards(u);
            var evader = ai as IHazardEvader;
            var cmd = evader != null ? evader.Evade(this, u) : null;
            AnswerHazards(u);   // it has had its say on them: not woken for them again (it looks again when next ready)
            return cmd;
        }

        /// <summary>A stable number in [0, 1) for this pair of ids (FNV-1a, then a final mix).</summary>
        private static float HashRoll(string a, string b)
        {
            uint h = 2166136261u;
            foreach (char c in a) { h ^= c; h *= 16777619u; }
            h ^= 0x9e3779b9u;
            foreach (char c in b) { h ^= c; h *= 16777619u; }
            h ^= h >> 15; h *= 0x2c1b3c6du; h ^= h >> 12; h *= 0x297a2d39u; h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216f;
        }

        // ------------------------------------------------------------------ after a unit settles

        private readonly List<KeyValuePair<string, System.Action>> whenSettled = new List<KeyValuePair<string, System.Action>>();

        /// <summary>
        /// Run 'act' once 'u' has settled: no dodge direction still to pick and no dash or shove under way (at once if it
        /// already has). For what has to happen where a unit ends up (Close The Loop teleporting to a target that dodged).
        /// Dropped if the unit dies first.
        /// </summary>
        public void WhenSettled(Unit u, System.Action act)
        {
            if (u == null || act == null) return;
            whenSettled.Add(new KeyValuePair<string, System.Action>(u.Id, act));
        }

        private void TickSettled()
        {
            for (int i = 0; i < whenSettled.Count; i++)
            {
                var u = GetUnit(whenSettled[i].Key);
                if (u != null && u.IsAlive && (IsGliding(u) || pendingDashes.Exists(d => d.UnitId == u.Id))) continue;
                var act = whenSettled[i].Value;
                whenSettled.RemoveAt(i--);
                if (u != null && u.IsAlive) act();
            }
        }
    }
}
