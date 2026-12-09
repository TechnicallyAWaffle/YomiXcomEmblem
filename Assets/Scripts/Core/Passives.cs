using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Always-on class traits, listed by id on UnitDefinition.Passives. Each rule subscribes once per battle
    /// and checks whether the unit involved has the passive. (An always-on dome is an ability instead: InnatePassive.)
    /// </summary>
    public static class Passives
    {
        public const string StrainReliefOnDodge = "strain_relief_on_dodge";   // Fighter: shed strain whenever you dodge (BattleSimulation.DodgeStrainRelief)
        public const string Ascension = "ascension";   // Monarch: below AscensionHealth, shakes off stuns and casts its LowHealthAction
        public const string KarranosSigil = "karranos_sigil";   // Duelist: breaking a weakpoint makes that enemy its NEMESIS (see AttachKarranosSigil)



        public static void Attach(BattleSimulation sim)
        {
            AttachKarranosSigil(sim);
            sim.Triggers.Subscribe(TriggerType.Dodged, ctx =>
            {
                if (ctx.Subject.Passives.Contains(StrainReliefOnDodge)) sim.AddStrain(ctx.Subject, -sim.Rules.DodgeStrainRelief);
            });
            sim.Hooks.Tick.Add((s, _) => Ascend(s));
            sim.Triggers.Subscribe(TriggerType.ActionResolved, ctx =>
            {
                var u = ctx.Subject;
                if (ctx.Action == null || u.Definition == null || ctx.Action != u.Definition.LowHealthAction || !u.Passives.Contains(Ascension)) return;
                sim.ApplyStatus(u, new StatusEffect { Id = StatusIds.Ascended, SourceId = u.Id, ExpiresAt = float.MaxValue }, u);
            });
            // Cooldowns that damage shortens (Mental Overload).
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx =>
            {
                float readyAt;
                foreach (var a in ctx.Subject.Actions)
                    if (a != null && a.CooldownPerDamageTaken > 0f && ctx.Subject.CooldownReadyAt.TryGetValue(a.Id, out readyAt) && readyAt > sim.Now)
                        ctx.Subject.CooldownReadyAt[a.Id] = readyAt - ctx.Amount * a.CooldownPerDamageTaken;
            });
        }

        /// <summary>The NEMESIS 'duelist' marked (Karranos Sigil), or null.</summary>
        public static StatusEffect NemesisOf(Unit marked, Unit duelist)
        {
            if (marked == null || duelist == null) return null;
            var s = marked.GetStatus(StatusIds.Nemesis);
            return s != null && s.SourceId == duelist.Id ? s : null;
        }

        /// <summary>Make 'foe' the NEMESIS of 'duelist' for NemesisSeconds (Karranos Sigil, Redirected Hostility): only one at a
        /// time, so a new one takes it off the last.</summary>
        public static void MarkNemesis(BattleSimulation sim, Unit duelist, Unit foe)
        {
            if (duelist == null || foe == null || !foe.IsAlive || foe.Team == duelist.Team) return;
            foreach (var u in sim.State.Units)
                if (u != foe && NemesisOf(u, duelist) != null) sim.RemoveStatus(u, StatusIds.Nemesis);   // one NEMESIS at a time
            sim.ApplyStatus(foe, new StatusEffect { Id = StatusIds.Nemesis, SourceId = duelist.Id, ExpiresAt = sim.Now + sim.Rules.Passives.NemesisSeconds }, duelist);
        }

        /// <summary>The NEMESIS 'duelist' has now (alive), or null.</summary>
        public static Unit NemesisFor(BattleSimulation sim, Unit duelist)
        {
            if (duelist == null) return null;
            foreach (var u in sim.State.Units) if (u.IsAlive && NemesisOf(u, duelist) != null) return u;
            return null;
        }

        /// <summary>
        /// Karranos Sigil (the Duelist's, innate): breaking an enemy's weakpoint makes it the Duelist's NEMESIS for
        /// NemesisSeconds (only one at a time: a new one takes it off the last). The Duelist deals NemesisDamageBonus more
        /// damage to its NEMESIS, and when the NEMESIS attacks the Duelist it is parried at once: the Duelist parries it as
        /// Unsigned Rebuttal does (no damage or stun, and the parry's reward), and the NEMESIS is no longer its NEMESIS.
        /// </summary>
        private static void AttachKarranosSigil(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.WeakpointsBroken, ctx =>
            {
                var duelist = ctx.Subject; var foe = ctx.Other;
                if (duelist == null || foe == null || !foe.IsAlive || foe.Team == duelist.Team || !duelist.Passives.Contains(KarranosSigil)) return;
                MarkNemesis(sim, duelist, foe);
            });
            sim.AddHitRule(HitStage.Damage, (s, hit) =>
            {
                if (hit.Source != null && hit.Source.Passives.Contains(KarranosSigil) && NemesisOf(hit.Target, hit.Source) != null)
                    hit.DamageMultiplier *= 1f + s.Rules.Passives.NemesisDamageBonus;
            });
            // Before the hit roll: the NEMESIS's attack meets a parry, whatever it would have rolled. The parry is put up for
            // that hit alone (taken down again as it lands), unless the Duelist was parrying anyway.
            var autoParried = new HashSet<HitContext>();
            sim.AddHitRule(HitStage.Aiming, (s, hit) =>
            {
                var duelist = hit.Target; var foe = hit.Source;
                if (foe == null || duelist == null || foe == duelist || !duelist.IsAlive || !duelist.Passives.Contains(KarranosSigil) || NemesisOf(foe, duelist) == null) return;
                s.RemoveStatus(foe, StatusIds.Nemesis);
                hit.AccuracyBonus += 10f;   // it reaches the parry
                if (duelist.HasStatus(StatusIds.Parrying)) return;
                s.ApplyStatus(duelist, new StatusEffect
                {
                    Id = StatusIds.Parrying, SourceId = duelist.Id, ExpiresAt = s.Now + BattleSimulation.TickLength,
                    Flags = StatusFlags.NegatesDamage | StatusFlags.StunImmune | StatusFlags.Counters,
                }, duelist);
                autoParried.Add(hit);
            });
            sim.AddHitRule(HitStage.Resolved, (s, hit) =>
            {
                if (autoParried.Remove(hit) && hit.Target.HasStatus(StatusIds.Parrying)) s.RemoveStatus(hit.Target, StatusIds.Parrying);
            });
        }

        /// <summary>
        /// Ascension: below AscensionHealth its LowHealthAction is cast for it, whatever was holding it. Done at the end of the tick, so
        /// the hit (and any Unravel with it) has fully landed. An Unravel can still interrupt that cast: it is made again once it can act.
        /// </summary>
        private static void Ascend(BattleSimulation sim)
        {
            foreach (var u in sim.State.Units.ToArray())
            {
                if (!u.IsAlive || u.Health <= 0f || !u.Passives.Contains(Ascension) || u.HasStatus(StatusIds.Ascended)) continue;
                var def = u.Definition != null ? u.Definition.LowHealthAction : null;
                if (def == null || u.Health >= u.MaxHealth * sim.Rules.Passives.AscensionHealth) continue;
                if (u.ActiveAction != null && u.ActiveAction.Definition == def) continue;
                if (u.SpentOnce.Contains(Ascension) && u.Phase == UnitPhase.Stunned) continue;
                u.SpentOnce.Add(Ascension);
                sim.ForceAction(u, def, u.Id);
            }
        }
    }
}
