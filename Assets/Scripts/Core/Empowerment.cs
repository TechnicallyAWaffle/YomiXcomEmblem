using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// EMPOWERED, a state any ability can be in: while it is, it has its source's special effects. A One Ability Etching with a
    /// condition (EtchingDefinition.When: Emergency, Wait, Go) makes its ability EMPOWERED while the condition holds: a
    /// StatusIds.Empowered status on the unit carrying the Etching's changes for that ability (its ActionModifiers name it), one
    /// per Etching, so they stack. Burst's changes come the same way, as StatusIds.Primed, without being EMPOWERED. A use that
    /// started while they were on keeps them until it lands. The order tile of an EMPOWERED ability pulses (IsEmpowered).
    /// </summary>
    public static class Empowerment
    {
        /// <summary>Is 'actionId' EMPOWERED on 'u' now?</summary>
        public static bool IsEmpowered(Unit u, string actionId)
        {
            if (u == null || string.IsNullOrEmpty(actionId)) return false;
            foreach (var s in u.Statuses)
                if (s.Id == StatusIds.Empowered && s.ActionModifiers != null && s.ActionModifiers.Count > 0 && s.ActionModifiers[0].ActionId == actionId) return true;
            return false;
        }

        /// <summary>Every tick: each condition's status on or off.</summary>
        public static void Tick(BattleSimulation sim, Unit u)
        {
            if (u.GrantedConditions == null || u.GrantedConditions.Count == 0) return;
            for (int i = 0; i < u.GrantedConditions.Count; i++) Refresh(sim, u, u.GrantedConditions[i], i);
        }

        /// <summary>Right now, not waiting for the tick (an Etching taken away: EtchingSuppression): statuses whose condition is gone go.</summary>
        public static void Refresh(BattleSimulation sim, Unit u)
        {
            foreach (var s in u.Statuses.ToArray())
            {
                var key = s.Origin as Key;
                if (key != null && (key.Index >= u.GrantedConditions.Count || !key.Matches(u.GrantedConditions[key.Index]))) sim.RemoveStatus(u, s);
            }
            Tick(sim, u);
        }

        /// <summary>What a condition's status is put on by (its Origin): which of the unit's conditions it is.</summary>
        private class Key
        {
            public int Index; public string ActionId; public int Slot;
            public bool Matches(GrantedCondition c) { return c.ActionId == ActionId && c.Slot == Slot; }
            public override bool Equals(object o) { var k = o as Key; return k != null && k.Index == Index && k.ActionId == ActionId && k.Slot == Slot; }
            public override int GetHashCode() { return Index * 31 + (ActionId ?? "").GetHashCode() + Slot * 7; }
        }

        private static void Refresh(BattleSimulation sim, Unit u, GrantedCondition c, int index)
        {
            var key = new Key { Index = index, ActionId = c.ActionId, Slot = c.Slot };
            string id = c.Empowered ? StatusIds.Empowered : StatusIds.Primed;
            StatusEffect held = null;
            foreach (var s in u.Statuses) if (s.Id == id && Equals(s.Origin, key)) { held = s; break; }
            bool on = Holds(sim, u, c);
            // A use that started with them keeps them until it lands (its recovery is worked out then).
            if (!on && held != null && u.ActiveAction != null && u.ActiveAction.Definition != null && u.ActiveAction.Definition.Id == c.ActionId) on = true;
            if (on == (held != null)) return;
            if (!on) { sim.RemoveStatus(u, held); return; }
            sim.ApplyStatus(u, new StatusEffect
            {
                Id = id, SourceId = u.Id, Origin = key, ExpiresAt = float.MaxValue,
                ActionModifiers = c.Modifiers != null ? new List<ActionModifier>(c.Modifiers) : new List<ActionModifier>(),
            }, u);
        }

        /// <summary>Does 'c''s condition hold on 'u' now?</summary>
        public static bool Holds(BattleSimulation sim, Unit u, GrantedCondition c)
        {
            switch (c.When)
            {
                case AbilityCondition.LowHealth:
                    return u.MaxHealth > 0f && u.Health < u.MaxHealth * c.Param("health_below", 0.3f);
                case AbilityCondition.ReadyFor:
                {
                    var def = Ability(u, c.ActionId);
                    if (def == null) return false;
                    float cooldown = u.ActionStat(def, ActionStat.Cooldown);
                    float since = ReadySince(sim, u, c.ActionId);
                    return since >= 0f && cooldown > 0f && since >= cooldown * c.Param("ready_share", 0.5f);
                }
                case AbilityCondition.JustReady:
                {
                    float since = ReadySince(sim, u, c.ActionId);
                    return since >= 0f && since < c.Param("seconds", 1f);
                }
                case AbilityCondition.FirstUses:
                {
                    var uses = u.GetState<EtchingUseState>();
                    return (uses != null ? uses.Count("use:" + c.ActionId) : 0) < Mathf.RoundToInt(c.Param("uses", 2f));
                }
            }
            return false;
        }

        /// <summary>How long 'actionId' has been off cooldown (from the battle's start, if it never went on one); -1: on cooldown.</summary>
        public static float ReadySince(BattleSimulation sim, Unit u, string actionId)
        {
            float at;
            if (!u.CooldownReadyAt.TryGetValue(actionId, out at)) return sim.Now;
            return at > sim.Now ? -1f : sim.Now - at;
        }

        private static ActionDefinition Ability(Unit u, string id)
        {
            foreach (var a in u.KnownActions()) if (a != null && a.Id == id) return a;
            return null;
        }
    }
}
