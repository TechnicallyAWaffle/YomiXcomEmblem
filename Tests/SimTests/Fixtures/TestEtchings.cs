using System.Collections.Generic;
using TacticsGame.Core;

/// <summary>
/// The sim tests' Etchings, made in memory (EtchingDefinition.Make). A frozen fixture like TestKits: the shipped Etchings
/// are the assets under Assets/Etchings, checked by the Unity content tests. (Moved from ProgressionConfig.DefaultEtchings
/// in Phase 8.)
/// </summary>
public static class TestEtchings
{
    public static List<EtchingDefinition> All()
    {
        return new List<EtchingDefinition>
        {
            EtchingDefinition.Make(e => { e.Id = "minds_reach"; e.Name = "The Mind's Reach Grows"; e.Description = "Increase maximum strain by 30 and the range of all of your abilities by 30%."; })
                .Add(StatId.MaxStrain, 30f).MultAbility(ActionStat.Range, 1.3f),
            EtchingDefinition.Make(e => { e.Id = "senses_of_closure"; e.Name = "Senses of Closure"; e.Description = "Your targeted abilities wind up faster the closer you are to your target when the windup starts, up to 50% faster."; })
                .WithTrait(EtchingTraits.ClosingWindup, new BehaviorParam("max_bonus", 0.5f)),
            EtchingDefinition.Make(e => { e.Id = "senses_of_space"; e.Name = "Senses of Space"; e.Description = "Gain 2 m/s movement speed and 50% increased dash distance."; })
                .Add(StatId.MoveSpeed, 2f).Mult(StatId.DashDistance, 1.5f),
            EtchingDefinition.Make(e => { e.Id = "living_carapace"; e.Name = "Living Carapace"; e.Description = "Gain 30 maximum health. Guarding grants 25% more Block."; })
                .Add(StatId.MaxHealth, 30f).Mult(StatId.GuardBlock, 1.25f),
            EtchingDefinition.Make(e => { e.Id = "mantra_of_focus"; e.Name = "Mantra of Focus"; e.Description = "Reach Clear Mind 50% faster (stacks multiplicatively) and shed 5 more strain per second while in Clear Mind."; })
                .Mult(StatId.FocusDelay, 0.5f).Add(StatId.FocusStrainRelief, 5f),
            EtchingDefinition.Make(e => { e.Id = "persistent_algorithms"; e.Name = "Persistent Algorithms"; e.Description = "Using strain grants a stack of Compiled for 1 second, up to 5. Each stack reduces your strain costs by 10%, up to 50%."; })
                .WithTrait(EtchingTraits.Compiled, new BehaviorParam("seconds", 1f), new BehaviorParam("max_stacks", 5f), new BehaviorParam("per_stack", 0.1f), new BehaviorParam("max_reduction", 0.5f)),
            EtchingDefinition.Make(e => { e.Id = "etching_of_efficiency"; e.Name = "Etching of Efficiency"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability: 30% reduced cooldown (stacks multiplicatively)."; })
                .MultAbility(ActionStat.Cooldown, 0.7f),
            EtchingDefinition.Make(e => { e.Id = "etching_of_summation"; e.Name = "Etching of Summation"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability: 30% increased damage (stacks multiplicatively)."; })
                .MultAbility(ActionStat.Damage, 1.3f),
            EtchingDefinition.Make(e => { e.Id = "etching_of_complexity"; e.Name = "Etching of Complexity"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability: 50% increased range, radius and knockback (stacks multiplicatively)."; })
                .MultAbility(ActionStat.Range, 1.5f).MultAbility(ActionStat.AreaRadius, 1.5f).MultAbility(ActionStat.DisplaceDistance, 1.5f),
            EtchingDefinition.Make(e => { e.Id = "etching_of_recurrence"; e.Name = "Etching of Recurrence"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability: 40% increased duration of its stuns, buffs and debuffs (stacks multiplicatively)."; })
                .MultAbility(ActionStat.StunDuration, 1.4f).MultAbility(ActionStat.Duration, 1.4f),
            EtchingDefinition.Make(e => { e.Id = "burst_of_cognition"; e.Name = "Burst of Cognition"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability: 30% shorter windup (stacks multiplicatively)."; })
                .MultAbility(ActionStat.Windup, 0.7f),
            EtchingDefinition.Make(e => { e.Id = "processing_proxies"; e.Name = "Processing Proxies"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability: 30% shorter recovery (stacks multiplicatively)."; })
                .MultAbility(ActionStat.Recovery, 0.7f),
            EtchingDefinition.Make(e => { e.Id = "revenge_maxim"; e.Name = "Revenge Maxim"; e.Description = "After a Transcended Block, gain REVENGE for 1 second: your next ability in that time spends it and winds up 75% faster."; })
                .WithTrait(EtchingTraits.RevengeMaxim, new BehaviorParam("seconds", 1f), new BehaviorParam("windup_mult", 0.25f)),
            EtchingDefinition.Make(e => { e.Id = "suffer_beyond_your_limits"; e.Name = "Suffer Beyond Your Limits"; e.Description = "You can spend strain at or past maximum strain. A strain cost that goes past your maximum also costs health equal to 60% of it (20% less for each extra copy)."; })
                .WithTrait(EtchingTraits.SufferBeyond, new BehaviorParam("health_share", 0.6f), new BehaviorParam("per_copy", 0.2f)),
            EtchingDefinition.Make(e => { e.Id = "perception_for_violence"; e.Name = "Perception for Violence"; e.Description = "Your abilities wind up 30% faster against stunned enemies."; })
                .WithTrait(EtchingTraits.PerceptionForViolence, new BehaviorParam("bonus", 0.3f)),
            EtchingDefinition.Make(e => { e.Id = "cannibalize_cognition"; e.Name = "Cannibalize Cognition"; e.Description = "Dealing the killing blow to an enemy reduces your strain by 40."; })
                .WithTrait(EtchingTraits.CannibalizeCognition, new BehaviorParam("relief", 40f)),
            EtchingDefinition.Make(e => { e.Id = "despair_and_panic"; e.Name = "Despair and Panic"; e.Description = "Your abilities put 25% more strain on the enemies they hit."; })
                .Mult(StatId.StrainDealt, 1.25f),
            EtchingDefinition.Make(e => { e.Id = "imperceptible_steps"; e.Name = "Imperceptible Steps"; e.Description = "Gain 20% dodge. Dodging has a 50% chance to break every ranged attack winding up at you."; })
                .Add(StatId.Dodge, 0.2f).WithTrait(EtchingTraits.ImperceptibleSteps, new BehaviorParam("chance", 0.5f)),
            EtchingDefinition.Make(e => { e.Id = "body_on_strings"; e.Name = "Body On Strings"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability with no Transcend: it can be Transcended for +10 strain, making you Unstoppable while it winds up."; })
                .GrantsTranscend(TranscendGrant.UnstoppableWindup, 10f),
            EtchingDefinition.Make(e => { e.Id = "uncloud_the_mind"; e.Name = "Uncloud The Mind"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability with no Transcend: it can be Transcended for +15 strain, with no recovery."; })
                .GrantsTranscend(TranscendGrant.NoRecovery, 15f),
            EtchingDefinition.Make(e => { e.Id = "repetition_is_strength"; e.Name = "Repetition Is Strength"; e.Description = "Walking without stopping grants 0.25 movement speed per second walked. After 2 seconds of walking you are Unstoppable until you stop. Copies add more speed and cut the 2 seconds by 30% each."; })
                .WithTrait(EtchingTraits.RepetitionIsStrength, new BehaviorParam("speed_per_second", 0.25f), new BehaviorParam("unstoppable_after", 2f), new BehaviorParam("faster", 0.3f), new BehaviorParam("max_seconds", 8f)),
            EtchingDefinition.Make(e => { e.Id = "imprinted_memory"; e.Name = "Imprinted Memory"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability: 40% lower strain cost. An ability with no strain cost instead sheds 7 strain when used (copies add up)."; })
                .MultAbility(ActionStat.StrainOnSelf, 0.6f).Otherwise(ActionStat.StrainOnSelf, ModOp.Add, -7f),
            EtchingDefinition.Make(e => { e.Id = "witless"; e.Name = "Witless"; e.Description = "Gain 40% maximum health. You can no longer Block."; })
                .Mult(StatId.MaxHealth, 1.4f).Removes("block"),
            EtchingDefinition.Make(e => { e.Id = "dance_between_their_rage"; e.Name = "Dance Between Their Rage"; e.Description = "Gain 35% dodge. You can no longer Dash."; })
                .Add(StatId.Dodge, 0.35f).Removes("dash"),
            EtchingDefinition.Make(e => { e.Id = "fractures_of_stress"; e.Name = "Fractures Of Stress"; e.Description = "Once per battle, when a hit takes you under 30% health, become UNSTOPPABLE and heal 30% of your maximum health over 3 seconds."; })
                .WithTrait(EtchingTraits.FracturesOfStress, new BehaviorParam("below", 0.3f), new BehaviorParam("heal_share", 0.3f), new BehaviorParam("seconds", 3f), new BehaviorParam("once_per_battle", 1f)),
            EtchingDefinition.Make(e => { e.Id = "echo"; e.Name = "Echo"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability with no Transcend: it can be Transcended for +30 strain, putting it on no cooldown."; })
                .GrantsTranscend(TranscendGrant.NoCooldown, 30f),
            EtchingDefinition.Make(e => { e.Id = "flow_state"; e.Name = "Flow State"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability to grant you the option to Transcend it for +15 Strain. When Transcended, you gain 75% Dodge for 2s when cast."; })
                .GrantsTranscend(TranscendGrant.DodgeOnCast, 15f, new BehaviorParam("dodge", 0.75f), new BehaviorParam("seconds", 2f)),
            EtchingDefinition.Make(e => { e.Id = "untethered_to_sanity"; e.Name = "Untethered To Sanity"; e.Description = "Reduce your maximum Strain by 30%. Unravel's stun is 75% shorter for you."; })
                .Mult(StatId.MaxStrain, 0.7f).WithTrait(EtchingTraits.UntetheredToSanity, new BehaviorParam("stun_mult", 0.25f)),
            EtchingDefinition.Make(e => { e.Id = "quickness_and_lethargy"; e.Name = "Quickness And Lethargy"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability to grant the option to Transcend it for +25 Strain. When Transcended, the ability's windup is reduced by 75%, but its recovery is increased by 25%."; })
                .GrantsTranscend(TranscendGrant.QuickWindup, 25f, new BehaviorParam("windup_mult", 0.25f), new BehaviorParam("recovery_mult", 1.25f)),
            EtchingDefinition.Make(e => { e.Id = "stepweaver"; e.Name = "Stepweaver"; e.Description = "Reduce your maximum health and strain by 30%. Dash and Transcended Dash cost 75% less Strain."; })
                .Mult(StatId.MaxHealth, 0.7f).Mult(StatId.MaxStrain, 0.7f).MultAbility("dash", ActionStat.StrainOnSelf, 0.25f).MultAbility("dash", ActionStat.TranscendStrain, 0.25f),
            EtchingDefinition.Make(e => { e.Id = "avidous_march"; e.Name = "Avidous March"; e.Description = "Gain a burst of 100% increased movespeed at the start of each unique move action that decays to 25% over 0.75 seconds."; })
                .WithTrait(EtchingTraits.AvidousMarch, new BehaviorParam("start_bonus", 1f), new BehaviorParam("end_bonus", 0.25f), new BehaviorParam("seconds", 0.75f)),
            EtchingDefinition.Make(e => { e.Id = "desecrate_your_being"; e.Name = "Desecrate Your Being"; e.Description = "Becoming Unraveled deals 35% maximum health damage to you but no longer stuns you. Instead, you deal 50% more damage for as long as the stun would have lasted."; })
                .WithTrait(EtchingTraits.DesecrateYourBeing, new BehaviorParam("health_share", 0.35f), new BehaviorParam("damage_bonus", 0.5f)),
            EtchingDefinition.Make(e => { e.Id = "instinct_overtakes_methods"; e.Name = "Instinct Overtakes Methods"; e.Description = "Gain 50% Dodge. You now always automatically Dodge directly towards your target."; })
                .Add(StatId.Dodge, 0.5f).WithTrait(EtchingTraits.InstinctOvertakesMethods),
            EtchingDefinition.Make(e => { e.Id = "lucid_dreams"; e.Name = "Lucid Dreams"; e.Description = "While you have Clear Mind, your ability cooldowns are also reduced by 0.1s every 0.25 seconds."; })
                .WithTrait(EtchingTraits.LucidDreams, new BehaviorParam("every", 0.25f), new BehaviorParam("cut", 0.1f)),
            EtchingDefinition.Make(e => { e.Id = "eye_for_weakness"; e.Name = "Eye For Weakness"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto a damaging ability with no Transcend: it has a 25% chance to critically strike for 75% more damage. It can be Transcended for +10 strain, raising that chance to 50%."; })
                .AddAbility(ActionStat.CritChance, 0.25f).AddAbility(ActionStat.CritDamage, 0.75f)
                .GrantsTranscend(TranscendGrant.CritChance, 10f, new BehaviorParam("crit_chance", 0.5f)),
            EtchingDefinition.Make(e => { e.Id = "gaps_in_their_mind"; e.Name = "Gaps In Their Mind"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto a damaging ability: it exposes 1 weakpoint on enemies it hits (copies add up)."; })
                .AddAbility(ActionStat.Weakpoints, 1f),
            EtchingDefinition.Make(e => { e.Id = "brute_force"; e.Name = "Brute Force"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto a damaging ability with no Transcend: it can be Transcended for +15 strain, breaking up to 2 weakpoints on each enemy it hits, from any direction."; })
                .GrantsTranscend(TranscendGrant.BreakWeakpoints, 15f, new BehaviorParam("breaks", 2f)),
            EtchingDefinition.Make(e => { e.Id = "unwind_their_self"; e.Name = "Unwind Their Self"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto a damaging ability with no Transcend: it can be Transcended for +30 strain, exposing 4 weakpoints on enemies it hits for 3 seconds."; })
                .GrantsTranscend(TranscendGrant.ExposeWeakpoints, 30f, new BehaviorParam("count", 4f), new BehaviorParam("seconds", 3f)),
            EtchingDefinition.Make(e => { e.Id = "sight_beyond_sight"; e.Name = "Sight Beyond Sight"; e.Description = "Every 1.5 seconds, the nearest enemy within 10m has a weakpoint exposed."; })
                .WithTrait(EtchingTraits.SightBeyondSight, new BehaviorParam("every", 1.5f), new BehaviorParam("range", 10f)),
            EtchingDefinition.Make(e => { e.Id = "incessant"; e.Name = "Incessant"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability without a follow-up: for 1.5 seconds after it ends, you can re-cast it on the same target or location for +25 strain, ignoring its cooldown."; })
                .GrantsFollowupOf(FollowupGrant.Recast, 25f, new BehaviorParam("window", 1.5f)),
            EtchingDefinition.Make(e => { e.Id = "related_concepts"; e.Name = "Related Concepts"; e.Scope = EtchingScope.TwoAbilities; e.Description = "Etch into two abilities to link them. When one lands, the other becomes a linked ability: used straight after it (walking and dashing aside), it has 50% shorter windup and recovery."; })
                .GrantsFollowupOf(FollowupGrant.Linked, 0f, new BehaviorParam("speed", 0.5f)),
            EtchingDefinition.Make(e => { e.Id = "dissipation"; e.Name = "Dissipation"; e.Description = "Blocking costs +10 strain. Damage your Block stops reduces your strain by as much."; })
                .AddAbility("block", ActionStat.StrainOnSelf, 10f).WithTrait(EtchingTraits.Dissipation, new BehaviorParam("share", 1f)),
            EtchingDefinition.Make(e => { e.Id = "acceleration_bypass"; e.Name = "Acceleration Bypass"; e.Description = "Your Dash is 50% faster. Transcended Dash becomes an instant blink."; })
                .WithTrait(EtchingTraits.AccelerationBypass, new BehaviorParam("speed", 0.5f)),
            EtchingDefinition.Make(e => { e.Id = "steady_center"; e.Name = "Steady Center"; e.Description = "Passively recover 5 strain per second."; })
                .WithTrait(EtchingTraits.SteadyCenter, new BehaviorParam("per_second", 5f)),
            EtchingDefinition.Make(e => { e.Id = "clarity_from_aggravation"; e.Name = "Clarity From Aggravation"; e.Description = "Taking damage makes you recover 2 strain every 0.1 seconds for 1 second."; })
                .WithTrait(EtchingTraits.ClarityFromAggravation, new BehaviorParam("strain", 2f), new BehaviorParam("every", 0.1f), new BehaviorParam("seconds", 1f)),
            EtchingDefinition.Make(e => { e.Id = "hone_the_body"; e.Name = "Hone The Body"; e.Description = "Increase your maximum health by 50."; })
                .Add(StatId.MaxHealth, 50f),
            EtchingDefinition.Make(e => { e.Id = "hone_the_mind"; e.Name = "Hone The Mind"; e.Description = "Increase your maximum strain by 50."; })
                .Add(StatId.MaxStrain, 50f),
            EtchingDefinition.Make(e => { e.Id = "guarded_approach"; e.Name = "Guarded Approach"; e.Scope = EtchingScope.OneAbility; e.Description = "Etch onto an ability with no Transcend: it can be Transcended for +10 strain, giving you a 40 health shield for 1.5 seconds."; })
                .GrantsTranscend(TranscendGrant.ShieldOnCast, 10f, new BehaviorParam("shield", 40f), new BehaviorParam("seconds", 1.5f)),
        };
    }
}
