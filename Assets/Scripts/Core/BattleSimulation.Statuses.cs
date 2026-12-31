using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: Statuses and displacement: the helpers behaviors call.</summary>
    public partial class BattleSimulation
    {
        // ------------------------------------------------------------------ helpers for behaviors

        /// <summary>
        /// An ability started: each status on 'u' that its next abilities spend (StatusFlags.SpentOnAbility) loses a use (the last
        /// one ends it), and what it changes about 'def' goes with the ability: its windup already counted them, and its recovery
        /// and the rest read them from the instance (ActionInstance.Carried). Null when it spent nothing.
        /// </summary>
        internal List<ActionModifier> SpendOnAbility(Unit u, ActionDefinition def)
        {
            List<ActionModifier> carried = null;
            foreach (var s in u.Statuses.ToArray())
            {
                if (!s.Has(StatusFlags.SpentOnAbility)) continue;
                if (carried == null) carried = new List<ActionModifier>();
                if (s.ActionModifiers != null) foreach (var m in s.ActionModifiers) if (m.AppliesTo(def)) carried.Add(m);
                if (s.UsesLeft > 1) s.UsesLeft--;
                else RemoveStatus(u, s);
            }
            return carried;
        }

        /// <summary>
        /// Damage about to come off 'u's health: under a status that turns it into strain (StatusEffect.DamageAsStrain: Strange
        /// Axis), that share of it is added as strain and none of it is lost from health. Returns the health it does take, and
        /// the strain it gave in 'asStrain'.
        /// </summary>
        internal float TakeAsStrain(Unit u, float amount, out float asStrain)
        {
            asStrain = 0f;
            if (u == null || amount <= 0f) return amount;
            float share = 0f;
            foreach (var s in u.Statuses) share = Mathf.Max(share, s.DamageAsStrain);
            if (share <= 0f) return amount;
            asStrain = amount * share;
            AddStrain(u, asStrain);
            return 0f;
        }

        /// <summary>Apply (or refresh: same id replaces, or for a StatusIds.StacksAcrossAbilities status the same ability's) a status. Rooting a walking unit stops it where it stands.</summary>
        public void ApplyStatus(Unit target, StatusEffect status, Unit source)
        {
            if (target == null || !target.IsAlive) return;
            float oldAction = target.EffectiveActionSpeed(), oldMove = target.EffectiveMoveSpeed();
            bool stacks = StatusIds.StacksAcrossAbilities(status.Id);
            target.Statuses.RemoveAll(s => s.Id == status.Id && (!stacks || Equals(s.Origin, status.Origin)));   // refresh instead of stacking
            target.Statuses.Add(status);
            Emit(EventType.StatusApplied, source != null ? source.Id : null, target.Id, status.Id);
            EmitStatusTimer(target, status, source);
            HandleSpeedChange(target, oldAction, oldMove);
            if (status.Has(StatusFlags.Rooted) && target.Phase == UnitPhase.Moving) EndMove(target);
            if (status.Has(StatusFlags.Maddened)) TakeOver(target);
            if (Mathf.Abs(status.Force) > 1e-5f) ApplyStatus(target, ForceSystem.TiedTo(status), source);   // its FORCE, for as long as it lasts
        }

        /// <summary>
        /// MADNESS takes a unit over: the orders it had are dropped (its queue, a chase, a queued shot) and a walk stops, so
        /// MaddenedAI decides from its next moment on. A windup under way still lands.
        /// </summary>
        private void TakeOver(Unit u)
        {
            Plans.Drop(u);
            ClearChase(u);
            if (u.Phase == UnitPhase.Moving) { EndMove(u); }
            else if (u.Phase == UnitPhase.Recovery && u.Waiting) EndRecoveryNow(u);   // standing waiting: it acts at once
        }

        /// <summary>
        /// Can 'source' move 'u' against its will? Not an Unstoppable unit: no shove, pull, knockback, yank, lift, grab, slam
        /// or teleport by anyone else moves it (moving itself, it goes where it likes).
        /// </summary>
        public bool CanDisplace(Unit u, Unit source) { return u != null && (source == u || !u.IsUnstoppable); }

        /// <summary>Change a status's stat modifiers in place (Avidous March's fading burst): no new events but the speed
        /// change's (a walk restarts at its new speed).</summary>
        public void RetuneStatus(Unit u, StatusEffect status, List<Modifier> modifiers)
        {
            if (u == null || status == null) return;
            float oldAction = u.EffectiveActionSpeed(), oldMove = u.EffectiveMoveSpeed();
            status.Modifiers = modifiers;
            HandleSpeedChange(u, oldAction, oldMove);
        }

        /// <summary>Bring every cooldown 'u' is waiting on 'seconds' closer (Lucid Dreams).</summary>
        public void CutCooldowns(Unit u, float seconds)
        {
            if (u == null || seconds <= 0f || u.CooldownReadyAt.Count == 0) return;
            foreach (var id in u.CooldownReadyAt.Keys.ToList())
            {
                float at = u.CooldownReadyAt[id];
                if (at > Now) u.CooldownReadyAt[id] = Mathf.Max(Now, at - seconds);
            }
        }

        /// <summary>Statuses lasting at least this long count as "until removed" and get no timer.</summary>
        public const float UntimedStatus = 1e6f;

        /// <summary>Every (re)application of a timed status announces its end time, so the HUD can count it down (StatusTimer).
        /// To lengthen one, re-apply a copy with a later ExpiresAt (as Final Cut does with the trance).</summary>
        private void EmitStatusTimer(Unit target, StatusEffect status, Unit source)
        {
            // Held from several abilities at once: the one that lasts longest is what the HUD counts down.
            StatusEffect other = null;
            foreach (var s in target.Statuses) if (s != status && s.Id == status.Id && (other == null || s.ExpiresAt > other.ExpiresAt)) other = s;
            if (other != null) { if (status.ExpiresAt >= other.ExpiresAt) AnnounceLongest(target, status, source); return; }
            if (status.ExpiresAt >= UntimedStatus) return;
            Emit(EventType.StatusTimer, source != null ? source.Id : null, target.Id,
                new StatusTimerInfo { Id = status.Id, ExpiresAt = status.ExpiresAt, Duration = Mathf.Max(0f, status.ExpiresAt - Now) });
        }

        /// <summary>The timer of a status held from several abilities: its longest one's (until removed: no countdown, so the HUD drops its bar).</summary>
        private void AnnounceLongest(Unit target, StatusEffect longest, Unit source)
        {
            Emit(EventType.StatusTimer, source != null ? source.Id : null, target.Id,
                new StatusTimerInfo { Id = longest.Id, ExpiresAt = longest.ExpiresAt, Duration = Mathf.Max(0f, longest.ExpiresAt - Now) });
        }

        /// <summary>'gone' came off 'u': tell the view it ended, or, while another ability's is still on, how long that one has left.</summary>
        private void EmitStatusGone(Unit u, StatusEffect gone)
        {
            StatusEffect left = null;
            foreach (var s in u.Statuses) if (s != gone && s.Id == gone.Id && (left == null || s.ExpiresAt > left.ExpiresAt)) left = s;
            if (left == null) Emit(EventType.StatusExpired, u.Id, null, gone.Id);
            else if (gone.ExpiresAt > left.ExpiresAt) AnnounceLongest(u, left, GetUnit(left.SourceId));
        }

        /// <summary>A status's ExpiresAt was changed in place (a chain kept going): announce the new end, without re-applying it.</summary>
        public void RefreshStatusTimer(Unit target, StatusEffect status, Unit source) { EmitStatusTimer(target, status, source); }

        /// <summary>Set a status's stack count (Flowing Death's chain) and tell the view (StatusStacks).</summary>
        public void SetStacks(Unit u, StatusEffect status, int stacks)
        {
            if (status.Stacks == stacks) return;
            status.Stacks = stacks;
            Emit(EventType.StatusStacks, u.Id, u.Id, new StatusStacksInfo { Id = status.Id, Stacks = stacks });
        }

        /// <summary>Take the status 'id' off 'u', whichever abilities put it there.</summary>
        public bool RemoveStatus(Unit u, string id)
        {
            bool any = false;
            for (var s = u.GetStatus(id); s != null && RemoveStatus(u, s); s = u.GetStatus(id)) any = true;
            return any;
        }

        /// <summary>Take off 'u' the statuses 'specs' (an ability's) gave it, if 'sourceId' put them there. Others' of the same ids stay.</summary>
        public void RemoveStatusesFrom(Unit u, List<StatusSpec> specs, string sourceId)
        {
            foreach (var spec in specs)
            {
                var s = spec != null ? u.GetStatus(spec.Id, spec) : null;
                if (s != null && s.SourceId == sourceId) RemoveStatus(u, s);
            }
        }

        /// <summary>Take this one status off 'u' (another ability's of the same id stays).</summary>
        public bool RemoveStatus(Unit u, StatusEffect status)
        {
            int idx = status != null ? u.Statuses.IndexOf(status) : -1;
            if (idx < 0) return false;
            float oldAction = u.EffectiveActionSpeed(), oldMove = u.EffectiveMoveSpeed();
            u.Statuses.RemoveAt(idx);
            EmitStatusGone(u, status);
            HandleSpeedChange(u, oldAction, oldMove);
            ForceSystem.DropUntied(this, u);   // a FORCE it gave goes with it
            return true;
        }

        /// <summary>Shove a unit per def.Displace: away from its nearest enemy, knocked back from 'source', or pulled toward 'source' (stopping at arm's length).</summary>
        /// <summary>
        /// Take every debuff off 'u' (Mindmeld): each status an enemy of it put on it (its SourceId one of the other team).
        /// A stun, a hold or a lift is not a status and stays; so does anything it or an ally gave it. Returns how many went.
        /// </summary>
        public int CleanseDebuffs(Unit u, Unit by)
        {
            if (u == null || !u.IsAlive) return 0;
            int removed = 0;
            foreach (var s in u.Statuses.ToArray())
            {
                var source = GetUnit(s.SourceId);
                if (source == null || source.Team == u.Team) continue;
                RemoveStatus(u, s);
                removed++;
            }
            return removed;
        }

        /// <summary>Pull 'target' 'distance' metres over 'seconds' toward 'source' (stopping at arm's length), or, if it flies,
        /// straight down toward the ground (Suppress).</summary>
        public void Pull(Unit target, Unit source, float distance, float seconds)
        {
            if (target == null || !target.IsAlive || source == null || distance <= 0f) return;
            Vector3 from = target.Position, to;
            float? height = null;
            if (target.IsFlyer)
            {
                float ground = Terrain.OnGround(from).y;
                to = from; height = Mathf.Max(ground, from.y - distance);
            }
            else
            {
                Vector3 d = from - source.Position; d.y = 0f;
                float stop = source.BodyRadius + target.BodyRadius + 0.5f;
                if (d.magnitude <= stop) return;
                to = source.Position + d.normalized * Mathf.Max(stop, d.magnitude - distance);
                to.y = from.y;
            }
            Relocate(target, ClampShove(from, to), seconds, true, source, null, false, 0f, height);
        }

        public void DisplaceUnit(Unit target, Unit source, ActionDefinition def)
        {
            if (target == null || !target.IsAlive || def.DisplaceDistance <= 0f) return;
            float distance = source != null ? source.ActionStat(def, ActionStat.DisplaceDistance) : def.DisplaceDistance;
            Vector3 from = target.Position, to;
            float? height = null;   // one that flies goes straight through the air, up or down too
            if (def.Displace == DisplaceMode.TowardSource)
            {
                if (source == null) return;
                Vector3 d = from - source.Position; d.y = 0f;
                float stop = source.BodyRadius + target.BodyRadius + 0.5f;
                if (target.IsFlyer) { to = FlightSystem.PullEnd(target, source, distance); height = to.y; }
                else if (d.magnitude <= stop) return;
                else to = source.Position + d.normalized * Mathf.Max(stop, d.magnitude - distance);
                to.y = from.y;
            }
            else if (def.Displace == DisplaceMode.AwayFromEnemies)
            {
                var threat = NearestEnemy(target);
                if (threat == null) return;
                Vector3 away = from - threat.Position; away.y = 0f;
                if (away.sqrMagnitude < 1e-6f) away = Vector3.forward;
                to = from + away.normalized * distance;
                if (target.IsFlyer) { to = FlightSystem.PushEnd(target, threat.Position, distance); height = to.y; to.y = from.y; }
            }
            else if (def.Displace == DisplaceMode.AwayFromSource)
            {
                if (source == null) return;
                Vector3 away = from - source.Position; away.y = 0f;
                if (away.sqrMagnitude < 1e-6f) away = Vector3.forward;
                to = from + away.normalized * distance;
                if (target.IsFlyer) { to = FlightSystem.PushEnd(target, source.Position, distance); height = to.y; to.y = from.y; }
            }
            else return;
            Relocate(target, ClampShove(from, to), DisplaceDuration, true, source, null, false, 0f, height);
        }
    }
}
