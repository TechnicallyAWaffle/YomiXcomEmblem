using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>How a stat's number is written in the popup.</summary>
    public enum StatUnit { Plain, Count, Seconds, SecondsSigned, Metres, Percent, PercentSigned, PerSecond, MetresPerSecond, Multiplier, Signed, Degrees, Text }

    /// <summary>Where a stat sits in the popup: the top chips (how it is used), the stat grid, or what it costs.</summary>
    public enum StatGroup { Use, Effect, Cost }

    /// <summary>
    /// One kind of number an ability popup can show, with its standard label. Every ability that shows that kind of number
    /// shows it under the same label, written the same way. Headline: how strongly it wants one of the big cells at the top
    /// of the popup when the ability doesn't pick its own (ActionDefinition.HeadlineStats): higher first, 0 never.
    /// </summary>
    public class StatKind
    {
        public string Id, Label;
        public StatUnit Unit;
        public StatGroup Group;
        public int Headline;
        public StatKind(string id, string label, StatUnit unit, StatGroup group = StatGroup.Effect, int headline = 0)
        { Id = id; Label = label; Unit = unit; Group = group; Headline = headline; }
    }

    /// <summary>How a popup's number differs from the ability's own: Upgraded, for good (Etchings, rituals); Better or Worse
    /// for its user, for now (a status on the unit).</summary>
    public enum TipChange { None, Upgraded, Better, Worse }

    /// <summary>One number in an ability's popup: its kind, its label and value as shown, and what changed it from the
    /// ability's own.</summary>
    public class TipStat
    {
        public string Kind, Label, Value;
        public float Number;
        public StatGroup Group;
        public int Headline;
        public TipChange Change;
        public bool Modified { get { return Change != TipChange.None; } }
    }

    /// <summary>
    /// Every kind of number ability popups show (AbilityTip.Stat), by id. Labels are GameText lines ("stat.<id>"), so they
    /// can be reworded in Tuning &amp; Text; a {0} in one stands for its subject (a status, a unit, a linked ability).
    /// New kinds go here: keep them general ("Strikes", not "Flurry Strikes"), so abilities share them.
    /// </summary>
    public static class StatKinds
    {
        private static readonly Dictionary<string, StatKind> kinds = new Dictionary<string, StatKind>();

        private static void K(string id, string label, StatUnit unit, StatGroup group = StatGroup.Effect, int headline = 0)
        {
            kinds[id] = new StatKind(id, label, unit, group, headline);
        }

        static StatKinds()
        {
            // ---- how it is used (the chips across the top)
            K("windup", "Windup", StatUnit.Seconds, StatGroup.Use);
            K("recovery", "Recovery", StatUnit.Seconds, StatGroup.Use);
            K("cooldown", "Cooldown", StatUnit.Seconds, StatGroup.Use);
            K("range", "Range", StatUnit.Metres, StatGroup.Use);
            K("radius", "Radius", StatUnit.Metres, StatGroup.Use);
            K("cone", "Cone", StatUnit.Degrees, StatGroup.Use);
            K("width", "Width", StatUnit.Metres, StatGroup.Use);
            K("dome_height", "Dome Height", StatUnit.Metres, StatGroup.Use);
            K("max_charge", "Max Charge", StatUnit.Seconds, StatGroup.Use);
            K("max_channel", "Max Channel", StatUnit.Seconds, StatGroup.Use);
            K("target", "Target", StatUnit.Text, StatGroup.Use);

            // ---- what it does
            K("damage", "Damage", StatUnit.Plain, StatGroup.Effect, 100);
            K("damage_per_hit", "Damage per Hit", StatUnit.Plain, StatGroup.Effect, 100);
            K("damage_per_second", "Damage per Second", StatUnit.Plain, StatGroup.Effect, 95);
            K("bonus_damage", "Bonus Damage", StatUnit.Signed, StatGroup.Effect, 60);
            K("missing_health_damage", "Missing Health as Damage", StatUnit.Percent, StatGroup.Effect, 70);
            K("max_health_damage", "Max Health as Damage", StatUnit.Percent, StatGroup.Effect, 70);
            K("damage_vs_stunned", "Damage vs Stunned", StatUnit.Multiplier);
            K("crit_chance", "Crit Chance", StatUnit.Percent);
            K("crit_damage", "Crit Damage", StatUnit.PercentSigned);
            K("accuracy", "Accuracy", StatUnit.Percent);
            K("stun", "Stun Duration", StatUnit.Seconds, StatGroup.Effect, 80);
            K("stun_per_hit", "Stun per Hit", StatUnit.Seconds, StatGroup.Effect, 75);
            K("strain_dealt", "Strain Dealt", StatUnit.Signed, StatGroup.Effect, 40);
            K("strain_relief", "Strain Relieved", StatUnit.Plain, StatGroup.Effect, 60);
            K("strain_per_second", "Strain per Second", StatUnit.PerSecond, StatGroup.Effect, 55);
            K("self_strain_per_second", "Self Strain per Second", StatUnit.PerSecond, StatGroup.Effect, 50);
            K("strain_taken", "Strain Taken On", StatUnit.Plain, StatGroup.Effect, 55);
            K("ally_strain", "Ally Strain", StatUnit.Signed, StatGroup.Effect, 30);
            K("heal", "Heal", StatUnit.Plain, StatGroup.Effect, 90);
            K("heal_per_second", "Heal per Second", StatUnit.Plain, StatGroup.Effect, 85);
            K("link_heal", "Link Heal per Second", StatUnit.Plain, StatGroup.Effect, 70);
            K("clone_share", "Copy's Health and Strain", StatUnit.Percent, StatGroup.Effect, 50);
            K("follow_speed", "Follow Speed", StatUnit.MetresPerSecond, StatGroup.Effect, 30);
            K("drag_distance", "Drag Distance", StatUnit.Metres, StatGroup.Effect, 30);
            K("heal_missing", "Heal of Missing Health", StatUnit.Percent, StatGroup.Effect, 80);
            K("heal_on_kill", "Heal on Kill", StatUnit.Plain, StatGroup.Effect, 40);
            K("shield", "Shield", StatUnit.Plain, StatGroup.Effect, 88);
            K("reflect", "Damage Reflected", StatUnit.Percent, StatGroup.Effect, 50);
            K("block_bonus", "Block Bonus", StatUnit.PercentSigned, StatGroup.Effect, 45);
            K("shield_arc", "Shield Arc", StatUnit.Degrees, StatGroup.Effect, 44);
            K("knockback", "Knockback", StatUnit.Metres, StatGroup.Effect, 30);
            K("pull", "Pull", StatUnit.Metres, StatGroup.Effect, 30);
            K("shove", "Shove", StatUnit.Metres);
            K("knock_up", "Knock-up Height", StatUnit.Metres);
            K("lift", "Lift Height", StatUnit.Metres);
            K("fly_height", "Flight Height", StatUnit.Metres);
            K("slam_height", "Slam Height", StatUnit.Metres);
            K("recoil", "Recoil", StatUnit.Metres);
            K("dash", "Dash Distance", StatUnit.Metres);
            K("blink", "Blink Distance", StatUnit.Metres);
            K("blink_height", "Blink Height", StatUnit.Metres);
            K("min_distance", "Minimum Distance", StatUnit.Metres);
            K("retreat", "Retreat", StatUnit.Metres);
            K("bound", "Bound Distance", StatUnit.Metres);
            K("bound_height", "Bound Height", StatUnit.Metres);
            K("teleport", "Teleport Range", StatUnit.Metres);
            K("projectiles", "Projectiles", StatUnit.Count, StatGroup.Effect, 50);
            K("strikes", "Strikes", StatUnit.Count, StatGroup.Effect, 50);
            K("casts", "Casts", StatUnit.Count, StatGroup.Effect, 50);
            K("explosions", "Explosions", StatUnit.Count, StatGroup.Effect, 50);
            K("redirects", "Redirects", StatUnit.Count);
            K("parts", "Parts", StatUnit.Count);
            K("summons", "{0} Summoned", StatUnit.Count, StatGroup.Effect, 50);
            K("interval", "Interval", StatUnit.Seconds);
            K("delay", "Delay", StatUnit.Seconds);
            K("spread", "Spread", StatUnit.Degrees);
            K("projectile_speed", "Projectile Speed", StatUnit.MetresPerSecond);
            K("projectile_max_speed", "Projectile Top Speed", StatUnit.MetresPerSecond);
            K("projectile_lifetime", "Projectile Lifetime", StatUnit.Seconds);
            K("projectile_radius", "Projectile Radius", StatUnit.Metres);
            K("blast_radius", "Blast Radius", StatUnit.Metres);
            K("beam_range", "Beam Range", StatUnit.Metres);
            K("rift_radius", "Rift Radius", StatUnit.Metres);
            K("duration", "Duration", StatUnit.Seconds, StatGroup.Effect, 45);
            K("zone_duration", "Zone Duration", StatUnit.Seconds, StatGroup.Effect, 45);
            K("window", "Window", StatUnit.Seconds, StatGroup.Effect, 40);
            K("length", "Length", StatUnit.Metres);
            K("height", "Height", StatUnit.Metres);
            K("max_length", "Max Length", StatUnit.Metres);
            K("snap_delay", "Snap Delay", StatUnit.Seconds);
            K("action_speed", "Action Speed", StatUnit.Multiplier);
            K("growth", "Growth per Second", StatUnit.PercentSigned);
            K("amp", "Bonus per Use", StatUnit.PercentSigned);
            K("full_charge", "Full Charge Bonus", StatUnit.Multiplier, StatGroup.Effect, 35);
            K("full_charge_damage", "Full Charge Damage", StatUnit.Multiplier);
            K("full_charge_heal", "Full Charge Heal", StatUnit.Multiplier);
            K("weakpoints", "Weakpoints Exposed", StatUnit.Count, StatGroup.Effect, 40);
            K("self_weakpoints", "Weakpoints on You", StatUnit.Count);
            K("weakpoints_broken", "Weakpoints Broken", StatUnit.Count, StatGroup.Effect, 40);
            K("weakpoint_duration", "Weakpoint Duration", StatUnit.Seconds);
            K("stacks", "Stacks Needed", StatUnit.Count);
            K("hysteria", "HYSTERIA Gained", StatUnit.Signed, StatGroup.Effect, 30);
            K("hysteria_per_hit", "HYSTERIA per Hit", StatUnit.Signed);
            K("hysteria_per_second", "HYSTERIA per Second", StatUnit.PerSecond);
            K("hysteria_on_kill", "HYSTERIA on Kill", StatUnit.Signed);
            K("hysteria_limit", "HYSTERIA Limit", StatUnit.Count);
            K("hysteria_damage", "HYSTERIA Damage per Stack", StatUnit.PerSecond);
            K("frenzied_drain", "Strain per Second when Insane", StatUnit.PerSecond);
            K("hasten", "Temperance Hastened", StatUnit.Seconds);
            K("step_windup", "Windup per Use", StatUnit.SecondsSigned);
            K("step_cooldown", "Cooldown per Use", StatUnit.SecondsSigned);
            K("step_range", "Range Lost per Use", StatUnit.Metres);
            K("final_cooldown", "Final Cooldown", StatUnit.Seconds);
            K("heavy_after", "Heavy After", StatUnit.Count);
            K("heavy_damage", "Heavy Damage", StatUnit.Multiplier);
            K("nemesis_duration", "Duration vs NEMESIS", StatUnit.Multiplier);
            K("fall_damage", "Fall Damage", StatUnit.Multiplier);
            K("air_speed", "Slam Speed", StatUnit.Multiplier);
            K("target_strain_bonus", "Damage per Target Strain", StatUnit.PercentSigned);
            K("own_strain_bonus", "Damage per Self Strain", StatUnit.PercentSigned);
            K("transcend_damage", "Transcend Damage", StatUnit.Signed, StatGroup.Effect, 20);
            K("transcend_hysteria", "Transcend HYSTERIA", StatUnit.Signed);
            K("unravel_damage", "Damage on Unravel", StatUnit.Plain);
            K("unravel_stun", "Stun on Unravel", StatUnit.Seconds);
            K("headbutt", "Headbutt Damage", StatUnit.Plain, StatGroup.Effect, 60);
            K("bonus_range", "Bonus Range", StatUnit.Metres, StatGroup.Effect, 70);
            K("bonus_crit", "Critical Strike Chance", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("guard_break", "Guard Break Duration", StatUnit.Seconds, StatGroup.Effect, 60);
            K("ricochet_effectiveness", "Ricochet Effectiveness", StatUnit.Percent, StatGroup.Effect, 70);
            K("ricochet_range", "Ricochet Range", StatUnit.Metres, StatGroup.Effect, 60);
            K("debuff_per_damage", "Debuff Duration per Damage", StatUnit.SecondsSigned, StatGroup.Effect, 70);
            K("schemas_gained", "Schemas Gained", StatUnit.Count, StatGroup.Effect, 60);
            K("unravel_threshold", "Unravel Threshold per Stack", StatUnit.Percent, StatGroup.Effect, 70);
            K("execute_threshold", "Execution Threshold", StatUnit.Percent, StatGroup.Effect, 70);
            K("shot_range", "Shot Range", StatUnit.Metres);
            K("max_grasp", "Maximum Grasp on Kill", StatUnit.Signed, StatGroup.Effect, 40);
            K("transcend_strain_relief", "Transcend Strain Relieved", StatUnit.PercentSigned, StatGroup.Effect, 20);
            K("transcend_damage_share", "Transcend Damage", StatUnit.PercentSigned, StatGroup.Effect, 20);
            K("status_duration", "{0} Duration", StatUnit.Seconds, StatGroup.Effect, 70);
            K("block_pierce", "Block Pierce", StatUnit.Percent);
            K("full_charge_stun", "Full Charge Stun", StatUnit.Multiplier);
            K("follow_ups", "Follow-ups", StatUnit.Count, StatGroup.Effect, 30);
            K("follow_up_cost", "Follow-up Strain Cost", StatUnit.Multiplier);
            K("follow_up_window", "Follow-up Window", StatUnit.Seconds);
            K("min_windup", "Minimum Windup", StatUnit.Seconds);
            K("kill_extends", "Extended on Kill", StatUnit.SecondsSigned);
            K("transcend_accuracy", "Transcend Accuracy", StatUnit.PercentSigned);
            K("transcend_pierce", "Transcend Block Pierce", StatUnit.Percent);
            K("transcend_distance", "Transcend Distance", StatUnit.Multiplier);
            K("heavy_block_cooldown", "Cooldown after Heavy Hit", StatUnit.Seconds);
            K("counter_strikes", "Counter Strikes", StatUnit.Count, StatGroup.Effect, 50);
            K("hysteria_interval", "Seconds per HYSTERIA", StatUnit.Seconds);
            K("burst_damage", "Final Burst Damage", StatUnit.Plain, StatGroup.Effect, 70);
            K("burst_stun", "Final Burst Stun", StatUnit.Seconds, StatGroup.Effect, 65);
            K("redirect_range", "Redirect Range", StatUnit.Metres);
            K("pull_speed", "Pull Speed", StatUnit.MetresPerSecond, StatGroup.Effect, 40);
            K("pull_seconds", "Pull Duration", StatUnit.Seconds);
            K("throw_damage", "Throw Damage", StatUnit.Plain, StatGroup.Effect, 80);
            K("hold", "Hold Duration", StatUnit.Seconds, StatGroup.Effect, 60);
            K("snap_damage", "Snap Damage", StatUnit.Plain, StatGroup.Effect, 70);
            K("snap_stun", "Snap Stun", StatUnit.Seconds, StatGroup.Effect, 60);
            K("headbutt_interval", "Headbutt Interval", StatUnit.Seconds);
            K("max_health_bonus", "Maximum Health", StatUnit.Signed, StatGroup.Effect, 70);
            K("max_strain_bonus", "Maximum Strain", StatUnit.Signed, StatGroup.Effect, 65);

            K("stun_per_weakpoint", "Stun per Weakpoint", StatUnit.Seconds, StatGroup.Effect, 75);
            K("damage_amp", "Damage Amp", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("nemesis_amp", "Damage Amp vs NEMESIS", StatUnit.PercentSigned, StatGroup.Effect, 65);
            K("windup_increase", "Windup Increase", StatUnit.PercentSigned);
            K("ally_radius", "Ally Radius", StatUnit.Metres);
            K("channel_per_stack", "Channel per Stack", StatUnit.SecondsSigned);
            K("fracture_bonus", "Damage per FRACTURE", StatUnit.PercentSigned);
            K("shockwave_share", "Shockwave Strength", StatUnit.Percent);
            K("sparks", "Sparks", StatUnit.Count, StatGroup.Effect, 60);
            K("full_charge_sparks", "Sparks at Full Charge", StatUnit.Count, StatGroup.Effect, 55);
            K("max_sparks", "Most Sparks Held", StatUnit.Count);

            // ---- what an Etching does (EtchingNumbers)
            K("haste", "HASTE", StatUnit.PercentSigned, StatGroup.Effect, 80);
            K("force", "FORCE", StatUnit.PercentSigned, StatGroup.Effect, 78);
            K("lifesteal", "LIFESTEAL", StatUnit.Percent, StatGroup.Effect, 76);
            K("dodge", "Dodge", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("speed_start", "Starting Speed", StatUnit.PercentSigned, StatGroup.Effect, 60);
            K("speed_end", "Decays To", StatUnit.PercentSigned, StatGroup.Effect, 55);
            K("decay", "Decays Over", StatUnit.Seconds, StatGroup.Effect, 50);
            K("move_speed", "Move Speed", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("speed_growth", "Speed per Second", StatUnit.PercentSigned, StatGroup.Effect, 60);
            K("grows_for", "Grows For", StatUnit.Seconds, StatGroup.Effect, 45);
            K("unstoppable_after", "Unstoppable After", StatUnit.Seconds, StatGroup.Effect, 55);
            K("climb_speed", "Climb Speed", StatUnit.PercentSigned, StatGroup.Effect, 50);
            K("dash_speed", "Dash Speed", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("stun_change", "Stun Duration", StatUnit.PercentSigned, StatGroup.Effect, 60);
            K("windup_change", "Windup", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("recovery_change", "Recovery", StatUnit.PercentSigned, StatGroup.Effect, 60);
            K("point_blank_windup", "Windup at Point-blank", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("stunned_windup", "Windup vs Stunned", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("cooldown_change", "Cooldown", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("unravel_stun_change", "Unravel Stun", StatUnit.PercentSigned, StatGroup.Effect, 60);
            K("damage_bonus", "Damage Bonus", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("max_health_lost", "Max Health Lost", StatUnit.Percent, StatGroup.Effect, 60);
            K("max_health_healed", "Max Health Healed", StatUnit.Percent, StatGroup.Effect, 70);
            K("below_health", "Below Health", StatUnit.Percent, StatGroup.Effect, 60);
            K("missing_health_haste", "HASTE at No Health", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("low_strain_haste", "HASTE at No Strain", StatUnit.PercentSigned, StatGroup.Effect, 70);
            K("high_strain_force", "FORCE at Max Strain", StatUnit.PercentSigned, StatGroup.Effect, 69);
            K("strain_released", "Strain Released", StatUnit.Percent, StatGroup.Effect, 60);
            K("blocked_relief", "Blocked Damage as Relief", StatUnit.Percent, StatGroup.Effect, 60);
            K("cost_per_stack", "Strain Cost per Stack", StatUnit.PercentSigned, StatGroup.Effect, 60);
            K("cost_cap", "Most Saved", StatUnit.PercentSigned, StatGroup.Effect, 40);
            K("max_stacks", "Max Stacks", StatUnit.Count, StatGroup.Effect, 55);
            K("overspend_health", "Overspend Paid in Health", StatUnit.Percent, StatGroup.Effect, 60);
            K("relief_per_second", "Strain Relieved per Second", StatUnit.Plain, StatGroup.Effect, 60);
            K("cooldown_per_second", "Extra Cooldown per Second", StatUnit.Seconds, StatGroup.Effect, 60);
            K("break_chance", "Chance to Break", StatUnit.Percent, StatGroup.Effect, 60);
            K("transcend_crit", "Transcend Crit Chance", StatUnit.Percent, StatGroup.Effect, 30);
            K("min_queued", "Abilities Queued", StatUnit.Count, StatGroup.Effect, 50);
            K("uses", "Uses per Battle", StatUnit.Count, StatGroup.Effect, 50);
            K("ready_for", "Time off Cooldown", StatUnit.Percent, StatGroup.Effect, 50);
            K("transcend_walk_cost", "Transcended Move", StatUnit.Signed, StatGroup.Cost);

            // ---- what it costs
            K("strain_cost", "Strain", StatUnit.Signed, StatGroup.Cost);
            K("strain_shed", "Strain Shed", StatUnit.Plain, StatGroup.Cost);
            K("health_cost", "Health", StatUnit.Plain, StatGroup.Cost);
            K("charge_strain", "Strain per Second Charging", StatUnit.PerSecond, StatGroup.Cost);
            K("hysteria_cost", "HYSTERIA", StatUnit.Signed, StatGroup.Cost);
            K("transcend_cost", "Transcend", StatUnit.Signed, StatGroup.Cost);
            K("transcend_cooldown", "Transcend Cooldown", StatUnit.Seconds, StatGroup.Cost);
            K("recast_cost", "Recast", StatUnit.Signed, StatGroup.Cost);
        }

        /// <summary>The kind 'id' (an unknown id: a plain, unstandardized one labelled with it).</summary>
        public static StatKind Get(string id)
        {
            StatKind k;
            return id != null && kinds.TryGetValue(id, out k) ? k : new StatKind(id ?? "", id ?? "", StatUnit.Text);
        }

        public static IEnumerable<StatKind> All { get { return kinds.Values; } }

        /// <summary>A kind's label, as edited in Tuning &amp; Text, with its subject put in for {0}.</summary>
        public static string Label(StatKind k, string subject = null)
        {
            string label = GameText.Get("stat." + k.Id, k.Label);
            return label.Contains("{0}") ? string.Format(label, subject ?? "") : label;
        }

        /// <summary>Seconds from here up are longer than any battle: an asset's way of saying "for good".</summary>
        public const float WholeBattle = 10000f;

        /// <summary>A number written the way its unit is: "1.5s", "4m", "25%", "+15", "x3", "20/s".</summary>
        public static string Format(StatUnit unit, float v)
        {
            switch (unit)
            {
                case StatUnit.Seconds: return v >= WholeBattle ? GameText.Get("tip.whole_battle", "Whole battle") : v <= 0f ? GameText.Get("tip.instant", "instant") : v.ToString("0.##") + "s";
                case StatUnit.SecondsSigned: return (v >= 0f ? "+" : "") + v.ToString("0.##") + "s";
                case StatUnit.Metres: return v.ToString("0.#") + "m";
                case StatUnit.Percent: return (v * 100f).ToString("0.#") + "%";
                case StatUnit.PercentSigned: return (v >= 0f ? "+" : "") + (v * 100f).ToString("0.#") + "%";
                case StatUnit.PerSecond: return (v > 0f ? "+" : "") + v.ToString("0.#") + "/s";
                case StatUnit.MetresPerSecond: return v.ToString("0.#") + " m/s";
                case StatUnit.Multiplier: return "x" + v.ToString("0.##");
                case StatUnit.Signed: return (v >= 0f ? "+" : "") + v.ToString("0.#");
                case StatUnit.Degrees: return v.ToString("0") + "°";
                case StatUnit.Count: return v.ToString("0");
                default: return v.ToString("0.#");
            }
        }
    }
}
