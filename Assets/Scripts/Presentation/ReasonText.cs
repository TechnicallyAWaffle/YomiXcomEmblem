using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The reasons the simulation gives, as the player reads them: why an order can't be given, why an action was broken off.
    /// Core compares its reasons by value, so it keeps its own words; only what is shown goes through here. A reason missing
    /// below shows as Core wrote it: add it here to make it editable (Tuning &amp; Text > Text > Reason).
    /// </summary>
    public static class ReasonText
    {
        private const string Needs = "needs ", NotDuring = "not during ";   // followed by the statuses (BattleSimulation.CanAfford)

        /// <summary>The reason with each word capitalised ("Out Of Range"), for a warning across the screen (BattleHUD.Alert).</summary>
        public static string Titled(string reason)
        {
            string text = Of(reason);
            if (string.IsNullOrEmpty(text)) return text;
            var letters = text.ToCharArray();
            for (int i = 0; i < letters.Length; i++)
                if (i == 0 || letters[i - 1] == ' ' || letters[i - 1] == '-') letters[i] = char.ToUpperInvariant(letters[i]);
            return new string(letters);
        }

        public static string Of(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return reason;
            switch (reason)
            {
                case "Composed form only": return GameText.Get("reason.composed_form_only", "Composed form only");
                case "Diverged form only": return GameText.Get("reason.diverged_form_only", "Diverged form only");
                case "Temperance is already here": return GameText.Get("reason.temperance_is_already_here", "Temperance is already here");
                case "Temperance isn't coming": return GameText.Get("reason.temperance_isnt_coming", "Temperance isn't coming");
                case "a Makina can't move": return GameText.Get("reason.a_makina_cant_move", "a Makina can't move");
                case "a Transcended Move can't be stopped": return GameText.Get("reason.a_transcended_move_cant_be_stopped", "a Transcended Move can't be stopped");
                case "already holding someone": return GameText.Get("reason.already_holding_someone", "already holding someone");
                case "always on": return GameText.Get("reason.always_on", "always on");
                case "can't be aimed freely": return GameText.Get("reason.cant_be_aimed_freely", "can't be aimed freely");
                case "can't be held": return GameText.Get("reason.cant_be_held", "can't be held");
                case "can't target the second unit": return GameText.Get("reason.cant_target_the_second_unit", "can't target the second unit");
                case "can't target yourself": return GameText.Get("reason.cant_target_yourself", "can't target yourself");
                case "charging: keep charging, move or release it": return GameText.Get("reason.charging_keep_charging_move_or_release_it", "charging: keep charging, move or release it");
                case "cooldown": return GameText.Get("reason.cooldown", "cooldown");
                case "crippled: can't dash": return GameText.Get("reason.crippled_cant_dash", "crippled: can't dash");
                case "destination out of range": return GameText.Get("reason.destination_out_of_range", "destination out of range");
                case "grappling: move, keep headbutting or throw": return GameText.Get("reason.grappling_move_keep_headbutting_or_throw", "grappling: move, keep headbutting or throw");
                case "immobilized": return GameText.Get("reason.immobilized", "immobilized");
                case "in the air": return GameText.Get("reason.in_the_air", "in the air");
                case "invalid target": return GameText.Get("reason.invalid_target", "invalid target");
                case "invalid unit": return GameText.Get("reason.invalid_unit", "invalid unit");
                case "it can't move": return GameText.Get("reason.it_cant_move", "it can't move");
                case "it can't Transcend its Move": return GameText.Get("reason.it_cant_transcend_its_move", "it can't Transcend its Move");
                case "it just hit them": return GameText.Get("reason.it_just_hit_them", "it just hit them");
                case "mid-jump": return GameText.Get("reason.mid_jump", "mid-jump");
                case "needs a PERPLEXED target": return GameText.Get("reason.needs_a_perplexed_target", "needs a PERPLEXED target");
                case "needs a target": return GameText.Get("reason.needs_a_target", "needs a target");
                case "no NEMESIS": return GameText.Get("reason.no_nemesis", "no NEMESIS");
                case "no action": return GameText.Get("reason.no_action", "no action");
                case "no line of sight": return GameText.Get("reason.no_line_of_sight", "no line of sight");
                case "no path": return GameText.Get("reason.no_path", "no path");
                case "no spark set": return GameText.Get("reason.no_spark_set", "no spark set");
                case "no target": return GameText.Get("reason.no_target", "no target");
                case "not an enemy": return GameText.Get("reason.not_an_enemy", "not an enemy");
                case "not charging": return GameText.Get("reason.not_charging", "not charging");
                case "not enough health": return GameText.Get("reason.not_enough_health", "not enough health");
                case "not focusing": return GameText.Get("reason.not_focusing", "not focusing");
                case "not grappling": return GameText.Get("reason.not_grappling", "not grappling");
                case "not moving": return GameText.Get("reason.not_moving", "not moving");
                case "nothing left to split": return GameText.Get("reason.nothing_left_to_split", "nothing left to split");
                case "nothing new to copy": return GameText.Get("reason.nothing_new_to_copy", "nothing new to copy");
                case "nothing to overwrite in reach": return GameText.Get("reason.nothing_to_overwrite_in_reach", "nothing to overwrite in reach");
                case "nothing to redirect": return GameText.Get("reason.nothing_to_redirect", "nothing to redirect");
                case "nothing to summon": return GameText.Get("reason.nothing_to_summon", "nothing to summon");
                case "only a squad unit": return GameText.Get("reason.only_a_squad_unit", "only a squad unit");
                case "only at death's door": return GameText.Get("reason.only_at_deaths_door", "only at death's door");
                case "only at max strain": return GameText.Get("reason.only_at_max_strain", "only at max strain");
                case "only at the unit it followed up on": return GameText.Get("reason.only_at_the_unit_it_followed_up_on", "only at the unit it followed up on");
                case "only on a friendly unit's turn": return GameText.Get("reason.only_on_a_friendly_units_turn", "only on a friendly unit's turn");
                case "only straight after the ability linking to it": return GameText.Get("reason.only_straight_after_the_ability_linking_to_it", "only straight after the ability linking to it");
                case "only the FATED enemy": return GameText.Get("reason.only_the_fated_enemy", "only the FATED enemy");
                case "only the marked enemy": return GameText.Get("reason.only_the_marked_enemy", "only the marked enemy");
                case "only your own Makina": return GameText.Get("reason.only_your_own_makina", "only your own Makina");
                case "out of range": return GameText.Get("reason.out_of_range", "out of range");
                case "pick a second unit to swap it with": return GameText.Get("reason.pick_a_second_unit_to_swap_it_with", "pick a second unit to swap it with");
                case "pick a second unit": return GameText.Get("reason.pick_a_second_unit", "pick a second unit");
                case "pick two different units": return GameText.Get("reason.pick_two_different_units", "pick two different units");
                case "redirect it or stop": return GameText.Get("reason.redirect_it_or_stop", "redirect it or stop");
                case "something in the way": return GameText.Get("reason.something_in_the_way", "something in the way");
                case "still channeling": return GameText.Get("reason.still_channeling", "still channeling");
                case "target hidden": return GameText.Get("reason.target_hidden", "target hidden");
                case "the bullet can't see them": return GameText.Get("reason.the_bullet_cant_see_them", "the bullet can't see them");
                case "the second unit is out of range": return GameText.Get("reason.the_second_unit_is_out_of_range", "the second unit is out of range");
                case "too far": return GameText.Get("reason.too_far", "too far");
                case "too far from the bullet": return GameText.Get("reason.too_far_from_the_bullet", "too far from the bullet");
                case "too much strain": return GameText.Get("reason.too_much_strain", "too much strain");
                case "unknown command": return GameText.Get("reason.unknown_command", "unknown command");
                case "charge broken": return GameText.Get("reason.charge_broken", "charge broken");
                case "condition lost": return GameText.Get("reason.condition_lost", "condition lost");
                case "damage": return GameText.Get("reason.damage", "damage");
                case "grasped": return GameText.Get("reason.grasped", "grasped");
                case "heavy impact": return GameText.Get("reason.heavy_impact", "heavy impact");
                case "mesmerize": return GameText.Get("reason.mesmerize", "mesmerize");
                case "overtaken": return GameText.Get("reason.overtaken", "overtaken");
                case "stun": return GameText.Get("reason.stun", "stun");
                case "stutter": return GameText.Get("reason.stutter", "stutter");
                case "voided": return GameText.Get("reason.voided", "voided");
                case "never came in range": return GameText.Get("reason.never_came_in_range", "never came in range");
                case "target lost": return GameText.Get("reason.target_lost", "target lost");
            }
            if (reason.StartsWith(Needs)) return GameText.Format("reason.needs", "needs {0}", reason.Substring(Needs.Length));
            if (reason.StartsWith(NotDuring)) return GameText.Format("reason.not_during", "not during {0}", reason.Substring(NotDuring.Length));
            return reason;
        }
    }
}
