using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// An Etching's own numbers (its Params, what its granted Transcend or follow-up costs) as popup stats (StatKinds), so
    /// its Description can stay in words. Its Unit and Action Modifiers aren't here: they are named by the stat they change
    /// (Presentation: EtchingTipView, StatText).
    /// A new Trait, Transcend grant, follow-up or condition with Params needs its lines here: ContentChecks warns about any
    /// Param of an Etching that nothing here reads (Unread).
    /// </summary>
    public class EtchingNumbers
    {
        public readonly List<TipStat> Lines = new List<TipStat>();
        private readonly EtchingDefinition etching;
        /// <summary>The Params its rule reads, each with the value it has when the asset doesn't set it (the Tuning window lists them).</summary>
        public readonly List<BehaviorParam> Defaults = new List<BehaviorParam>();

        private EtchingNumbers(EtchingDefinition e) { etching = e; }

        public static EtchingNumbers Of(EtchingDefinition e)
        {
            var n = new EtchingNumbers(e);
            if (e == null) return n;
            n.Condition();
            n.Trait();
            n.Transcend();
            n.Followup();
            return n;
        }

        /// <summary>The keys of its Params no line read: numbers the player is never told.</summary>
        public List<string> Unread()
        {
            var left = new List<string>();
            if (etching != null && etching.Params != null) foreach (var p in etching.Params) if (!Reads(p.Key)) left.Add(p.Key);
            return left;
        }

        private bool Reads(string key) { return Defaults.Exists(d => d.Key == key); }

        private float P(string key, float fallback)
        {
            if (!Reads(key)) Defaults.Add(new BehaviorParam(key, fallback));
            if (etching.Params != null) foreach (var p in etching.Params) if (p.Key == key) return p.Value;
            return fallback;
        }

        private void Add(string kind, float value)
        {
            var k = StatKinds.Get(kind);
            Lines.Add(new TipStat { Kind = k.Id, Label = StatKinds.Label(k), Value = StatKinds.Format(k.Unit, value), Number = value, Group = k.Group, Headline = k.Headline });
        }

        private void Condition()
        {
            switch (etching.When)
            {
                case AbilityCondition.LowHealth: Add("below_health", P("health_below", 0.3f)); break;
                case AbilityCondition.ReadyFor: Add("ready_for", P("ready_share", 0.5f)); break;
                case AbilityCondition.JustReady: Add("window", P("seconds", 1f)); break;
                case AbilityCondition.FirstUses: Add("uses", P("uses", 2f)); break;
            }
        }

        private void Trait()
        {
            switch (etching.Trait)
            {
                case EtchingTraits.ClosingWindup: Add("point_blank_windup", -P("max_bonus", 0.5f)); break;
                case EtchingTraits.Compiled:
                    Add("cost_per_stack", -P("per_stack", 0.1f));
                    Add("max_stacks", P("max_stacks", 5f));
                    Add("duration", P("seconds", 1f));
                    Add("cost_cap", -P("max_reduction", 0.5f));
                    break;
                case EtchingTraits.RevengeMaxim: Add("windup_change", P("windup_mult", 0.25f) - 1f); Add("window", P("seconds", 1f)); break;
                case EtchingTraits.SufferBeyond: Add("overspend_health", P("health_share", 0.6f)); P("per_copy", 0.2f); break;   // per_copy: only with a second copy
                case EtchingTraits.PerceptionForViolence: Add("stunned_windup", -P("bonus", 0.3f)); break;
                case EtchingTraits.CannibalizeCognition: Add("strain_relief", P("relief", 40f)); break;
                case EtchingTraits.ImperceptibleSteps: Add("break_chance", P("chance", 0.5f)); break;
                case EtchingTraits.RepetitionIsStrength:
                    Add("speed_growth", P("speed_per_second", 0.25f));
                    Add("unstoppable_after", P("unstoppable_after", 2f));
                    Add("grows_for", P("max_seconds", 8f));
                    P("faster", 0.3f); P("grace", 0.15f);   // a second copy's, and the slack between two walks
                    break;
                case EtchingTraits.UntetheredToSanity: Add("unravel_stun_change", P("stun_mult", 0.25f) - 1f); break;
                case EtchingTraits.DesecrateYourBeing: Add("damage_bonus", P("damage_bonus", 0.5f)); Add("max_health_lost", P("health_share", 0.35f)); break;
                case EtchingTraits.AvidousMarch: Add("speed_start", P("start_bonus", 1f)); Add("speed_end", P("end_bonus", 0.25f)); Add("decay", P("seconds", 0.75f)); break;
                case EtchingTraits.Dissipation: Add("blocked_relief", P("share", 1f)); break;
                case EtchingTraits.AccelerationBypass: Add("dash_speed", P("speed", 0.5f)); break;
                case EtchingTraits.SteadyCenter: Add("relief_per_second", P("per_second", 5f)); break;
                case EtchingTraits.ClarityFromAggravation:
                    Add("relief_per_second", P("strain", 2f) / Mathf.Max(BattleSimulation.TickLength, P("every", 0.1f)));
                    Add("duration", P("seconds", 1f));
                    break;
                case EtchingTraits.LucidDreams: Add("cooldown_per_second", P("cut", 0.1f) / Mathf.Max(BattleSimulation.TickLength, P("every", 0.25f))); break;
                case EtchingTraits.SightBeyondSight: Add("interval", P("every", 1.5f)); Add("range", P("range", 10f)); break;
                case EtchingTraits.FracturesOfStress:
                    Add("below_health", P("below", 0.3f));
                    Add("max_health_healed", P("heal_share", 0.3f));
                    Add("duration", P("seconds", 3f));
                    P("once_per_battle", 1f);   // said in words
                    break;
                case EtchingCombat.Lifesteal: Add("lifesteal", P("share", 0.2f)); break;
                case EtchingCombat.ClearMinded: Add("low_strain_haste", P("haste", 0.5f)); Add("high_strain_force", P("force", 0.5f)); break;
                case EtchingCombat.RedHaze: Add("missing_health_haste", P("per_missing", 1f)); break;
                case EtchingCombat.BufferOverflow: Add("strain_released", P("share", 0.5f)); Add("radius", P("radius", 15f)); break;
                case EtchingCombat.Weights: Add("move_speed", -P("move_slow", 0.3f)); Add("climb_speed", -P("height_slow", 0.6f)); Add("duration", P("seconds", 1f)); break;
                case EtchingCombat.Break: Add("stun_change", P("stun_bonus", 0.4f)); Add("force", -P("force_loss", 0.2f)); break;
                case EtchingCombat.Commitment: Add("haste", P("haste", 0.3f)); Add("min_queued", P("min_abilities", 3f)); break;
                case EtchingCombat.TranscendMove: Add("move_speed", P("speed", 1f)); Add("transcend_walk_cost", P("strain_per_second", 5f)); break;
                case EtchingCombat.VoidMove: Add("transcend_walk_cost", P("strain_per_second", 5f)); break;
                case EtchingCombat.HeavyDash: Add("stun", P("stun", 1f)); break;
            }
        }

        private void Transcend()
        {
            switch (etching.Grant)
            {
                case TranscendGrant.None: return;
                case TranscendGrant.DodgeOnCast: Add("dodge", P("dodge", 0.75f)); Add("duration", P("seconds", 2f)); break;
                case TranscendGrant.QuickWindup: Add("windup_change", P("windup_mult", 0.25f) - 1f); Add("recovery_change", P("recovery_mult", 1.25f) - 1f); break;
                case TranscendGrant.CritChance: Add("transcend_crit", P("crit_chance", 0.5f)); break;
                case TranscendGrant.BreakWeakpoints: Add("weakpoints_broken", P("breaks", 2f)); break;
                case TranscendGrant.ExposeWeakpoints: Add("weakpoints", P("count", 4f)); Add("weakpoint_duration", P("seconds", 3f)); break;
                case TranscendGrant.ShieldOnCast: Add("shield", P("shield", 40f)); Add("duration", P("seconds", 1.5f)); break;
                case TranscendGrant.Warp: Add("teleport", P("range", 20f)); Add("windup", P("windup", 1f)); break;
            }
            Add("transcend_cost", etching.GrantStrain);
        }

        private void Followup()
        {
            switch (etching.GrantsFollowup)
            {
                case FollowupGrant.Recast: Add("window", P("window", 1.5f)); Add("recast_cost", etching.FollowupStrain); break;
                case FollowupGrant.Linked: { float share = P("speed", 0.5f) - 1f; Add("windup_change", share); Add("recovery_change", share); break; }   // how long they take, not HASTE
            }
        }
    }
}
