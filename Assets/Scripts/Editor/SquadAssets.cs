using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

/// <summary>
/// Creates any missing squad, enemy and universal assets (abilities under Assets/Actions, units under Assets/Units, wherever
/// those folders have been moved to). The assets are the source of truth: this only writes an asset that doesn't exist
/// yet (from the init code below), and fills a description or a look that is still empty. Change an existing ability by
/// editing its asset (Inspector, or Tools > Combat Test > Tuning &amp; Text), never here. Delete an asset to regenerate it.
/// The DataVersion patches below are frozen history: they only bring an asset saved before version 15 up to date.
/// </summary>
public static class SquadAssets
{
    public struct Squad { public UnitDefinition Sharpshooter, Melee, Tank, Paradigm, Strategist, Duelist, Forsaken; }
    public struct Enemies { public UnitDefinition Sniper, Assassin, Skirmisher, Healer, Caster, Brutebeast, Wraith, Monarch, Zola, Primavaeran, Exemplar, Deliverance, Syne, Alio, Revl, Wex, Howler, Matriarch, Omen, FifthNotion, Obliterator, Convergence; }

    /// <summary>
    /// FROZEN at 15: assets are now the source of truth, so changes go into the assets and no new versions are added. New
    /// content is new assets (init code below, or made in the editor). The history, for assets saved before 15:
    /// Each version said: bump when the squad data changes in a way existing assets must pick up, and in the same change:
    ///   1. edit the init code below (what a freshly created asset gets), and
    ///   2. add an entry for the new version to ActionPatches (and the class's patches passed to Unit) that sets ONLY the fields that changed
    ///      (including clearing a value the new data no longer uses), keyed by asset file name.
    /// An older asset gets each newer version's patch once, in order; every other field keeps its Inspector value.
    /// A description that changed is replaced only if the asset still has an earlier default (add it to OldDescriptions).
    /// Assets older than PatchBaseline predate patches and are still reset to defaults and re-initialised in full.
    /// 2: universal Block, Fighter on strain instead of energy, target strain on every attack, follow-up abilities.
    /// 3: redo 2 with the reset (2 left the Fighter's old energy costs in place).
    /// 4: Take Aim 3s and not cancelled by your own actions, 1s Block, Steady Strikes replaces the Focused Strikes,
    ///    Final Cut keeps the trance (a kill extends it), Brace's block isn't worn down.
    /// 5: Final Cut gets a 4s cooldown.
    /// 6: universal Dash; each unit gets Block OR Dash (ranged dash, melee block).
    /// 7: Bash (Tank), Phantom Strike and Mesmerize (Fighter), Stutter and Lance of Destiny (Paradigm User).
    /// 8: Transcend: Block, Dash and Steady Strikes (no longer a follow-up) can be Transcended; every unit gets Block AND Dash.
    /// 10: the enemy types (Sniper, Assassin, Skirmisher, Healer): new assets only, nothing existing changes.
    /// 9: Subjugate and Torrent of Strife (Tank), Wrath and Fatebreak (Fighter), Second Mind, Wrinkles of Reality and
    ///    Amblivate (Paradigm User); Brace is stun immune; Trance and Wrath exclude each other.
    /// 11: Final Cut (Certainty) works in Wrath too; the Caster and Brutebeast (new assets, replacing the Gunner and Brawler).
    /// 12: Skyward Demise and Flickershots (Sharpshooter), Etching of Voracity and Praa's Truth (Fighter), Behemoth's Arrival
    ///    (Tank): new assets, handed to existing units by their unit patches.
    /// 13: Lethal Prescience and Swift Engagement (Fighter), Sanctity and Heretic's Ascent (Tank), Chronosphere (Paradigm User):
    ///    new assets, handed out by the unit patches.
    /// 14: Subjugate is Unstoppable while it winds up.
    /// 15: statuses store their bonuses as modifier lists and flags (StatusSpec): no data changes, but every ability asset is
    ///    re-saved so the old one-field-per-bonus layout is converted on disk (StatusSpec.OnAfterDeserialize reads it).
    /// 16: the Forsaken's Entropy is Strain again (its unit's StrainName and description); its new abilities are granted.
    /// </summary>
    public const int DataVersion = 16;

    /// <summary>The first version with a patch: assets from before it can't be patched and are rebuilt in full.</summary>
    public const int PatchBaseline = 7;

    /// <summary>Per version, per asset file name: the fields that version changed. Keep init above in step with these.</summary>
    private static readonly Dictionary<int, Dictionary<string, System.Action<ActionDefinition>>> ActionPatches =
        new Dictionary<int, Dictionary<string, System.Action<ActionDefinition>>>
    {
        { 8, new Dictionary<string, System.Action<ActionDefinition>>
            {
                { "SteadyStrikes", a => { a.IsFollowup = false; a.CanTranscend = true; a.TranscendStrain = 20f; } },
                { "Block", a => { a.CanTranscend = true; a.TranscendStrain = 15f; } },
                { "Dash", a => { a.CanTranscend = true; a.TranscendStrain = 15f; } },
            }
        },
        { 9, new Dictionary<string, System.Action<ActionDefinition>>
            {
                { "Brace", a => PatchStatus(a.SelfStatuses, StatusIds.Braced, s => s.Flags |= StatusFlags.StunImmune) },
                { "BattleTrance", a => PatchStatus(a.SelfStatuses, StatusIds.Trance, s => s.ForbidsActions = new List<string> { "wrath" }) },
            }
        },
        { 11, new Dictionary<string, System.Action<ActionDefinition>>
            {
                { "FinalCut", a => a.RequiredStatus = StatusIds.Trance + "|" + StatusIds.Wrath },
            }
        },
        { 14, new Dictionary<string, System.Action<ActionDefinition>>
            {
                { "Subjugate", a => a.SelfStatusesDuringWindup = new List<StatusSpec> { UnstoppableWindup() } },
            }
        },
    };

    // Unit patches are passed to Unit() by each Create* method (per version), since they hand out that class's new ability
    // assets. (8 needed none: EnsureUniversal hands out Block and Dash.)

    /// <summary>How long the universal Block guards for, in seconds.</summary>
    public const float BlockSeconds = 1f;

    public static Squad Create(GameObject viewPrefab, ActionDefinition rifleShot)
    {
        return new Squad
        {
            Sharpshooter = CreateSharpshooter(viewPrefab, rifleShot),
            Melee = CreateMelee(viewPrefab),
            Tank = CreateTank(viewPrefab),
            Paradigm = CreateParadigm(viewPrefab),
            Strategist = CreateStrategist(viewPrefab),   // after the Paradigm User: it takes two of the abilities made there
            Duelist = CreateDuelist(viewPrefab),
            Forsaken = CreateForsaken(viewPrefab),
        };
    }

    // ------------------------------------------------------------------ Sharpshooter: backline sniper, traps

    private static UnitDefinition CreateSharpshooter(GameObject viewPrefab, ActionDefinition rifleShot)
    {
        const string c = "Sharpshooter";
        var snipe = Action(c, "Snipe", a =>
        {
            Attack(a, "snipe", "Snipe", "snipe", range: 25f, windup: 1.6f, recovery: 0.6f, damage: 45f, accuracy: 1f, stun: 1f, strain: 25f, heavy: true);
            a.Cooldown = 5f;
        });
        var snapshot = Action(c, "Snapshot", a =>
        {
            Attack(a, "snapshot", "Snapshot", "basic_attack", range: 18f, windup: 0.35f, recovery: 0.4f, damage: 20f, accuracy: 1f, stun: 0.25f, strain: 8f);
            a.Cooldown = 3f;
        });
        var takeAim = Action(c, "TakeAim", a =>
        {
            SelfBuff(a, "take_aim", "Take Aim", "take_aim", windup: 0.4f, recovery: 0.2f, cooldown: 12f,
                new StatusSpec { Id = StatusIds.TakeAim, Duration = 3f });
            a.LinkedAction = snipe;
        });
        var marking = Action(c, "MarkingShot", a =>
        {
            Attack(a, "marking_shot", "Marking Shot", "basic_attack", range: 18f, windup: 0.6f, recovery: 0.4f, damage: 10f, accuracy: 1f, stun: 0.2f, strain: 4f);
            a.Cooldown = 10f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Marked, Duration = 8f }.Add(StatId.IncomingAccuracy, 0.25f).Add(StatId.Dodge, -0.25f) };
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Hidden, Duration = 4f }.With(StatusFlags.Untargetable | StatusFlags.BreaksOnDamage) };
        });
        var tracking = Action(c, "TrackingShot", a =>
        {
            Attack(a, "tracking_shot", "Tracking Shot", "basic_attack", range: 22f, windup: 2.2f, recovery: 0.6f, damage: 35f, accuracy: 1f, stun: 0.8f, strain: 20f, heavy: true);
            a.Cooldown = 8f;
            a.PiercesTerrain = true; a.BlockPierce = 0.5f;
            a.InterruptedByDamage = true; a.InterruptedByStun = true;
            a.ExtraCinematic = true;
        });
        var retaliate = Action(c, "Retaliate", a =>
        {
            SelfBuff(a, "retaliate", "Retaliate", "retaliate", windup: 0.2f, recovery: 0.2f, cooldown: 14f,
                new StatusSpec { Id = StatusIds.Retaliate, Duration = 6f }.Add(StatId.Dodge, 0.3f).Add(StatId.DashDistance, 2f));
            a.LinkedAction = snapshot;
        });
        var trap = Action(c, "Trap", a =>
        {
            a.Id = "trap"; a.DisplayName = "Trap"; a.BehaviorId = "trap";
            a.Targeting = TargetType.Position; a.Range = 10f; a.IsRanged = false;
            a.Windup = 0.5f; a.Recovery = 0.4f; a.Cooldown = 12f;
            a.Shape = AreaShape.Circle; a.AreaRadius = 1.2f; a.TrapArmDelay = 1.5f; a.TrapLifetime = 30f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Rooted, Duration = 3f }.With(StatusFlags.Rooted),
                new StatusSpec { Id = StatusIds.Marked, Duration = 8f }.Add(StatId.IncomingAccuracy, 0.25f).Add(StatId.Dodge, -0.25f),
            };
        });

        var skyward = Action(c, "SkywardDemise", a =>
        {
            // Leap 12m across and 8m up, hovering (and hitting 50% harder) for 2.5s: LeapBehavior.
            a.Id = "skyward_demise"; a.DisplayName = "Skyward Demise"; a.BehaviorId = "leap";
            a.Targeting = TargetType.Position; a.Range = 12f; a.IsRanged = false;
            a.Windup = 0.7f; a.Recovery = 0.3f; a.Cooldown = 14f;
            a.Impact = ImpactType.Heavy; a.Damage = 0f; a.StunDuration = 0f;
            a.DisplaceDistance = 8f;   // how high
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Skyward, Duration = 2.5f }.Mult(StatId.DamageDealt, 1.5f) };
        });
        var flicker = Action(c, "Flickershots", a =>
        {
            Attack(a, "flickershots", "Flickershots", "chain_attack", range: 10f, windup: 0.3f, recovery: 0.2f, damage: 8f, accuracy: 1f, stun: 0.2f, strain: 4f);
            a.Cooldown = 8f;
            a.ChainFollowups = 2; a.ChainCostMultiplier = 1f; a.ChainWindow = 1.5f;   // two more on the same target, cooldown or not
            a.IsFollowup = true;
        });

        var flurry = Action(c, "Flurry", a =>
        {
            // 4s of 2.5x action speed and +50% dodge, but only the basic attack can be used (BasicAttackOnly).
            SelfBuff(a, "flurry", "Flurry", "self_buff", windup: 0.7f, recovery: 0f, cooldown: 17f,
                new StatusSpec { Id = StatusIds.Flurry, Duration = 4f }.Mult(StatId.ActionSpeed, 2.5f).Add(StatId.Dodge, 0.5f).With(StatusFlags.BasicAttackOnly));
            a.StrainOnSelf = 30f;
        });
        var pierce = Action(c, "PierceTheWound", a =>
        {
            Attack(a, "pierce_the_wound", "Pierce The Wound", "basic_attack", range: 11f, windup: 0.3f, recovery: 0.3f, damage: 12f, accuracy: 1f, stun: 0.3f, strain: 6f);
            a.Cooldown = 9f;
            a.StunnedDamageMultiplier = 2f;   // double damage on a stunned target
        });
        var extricate = Action(c, "Extricate", a =>
        {
            // A heavy shot whose recoil blasts the Sharpshooter 5m back (RecoilShotBehavior).
            Attack(a, "extricate", "Extricate", "recoil_shot", range: 11f, windup: 0.4f, recovery: 0.7f, damage: 16f, accuracy: 1f, stun: 0.7f, strain: 10f, heavy: true);
            a.Cooldown = 11f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("recoil", 5f) };
        });
        var unmaker = Action(c, "MarkOfTheUnmaker", a =>
        {
            // Stacks Unmake; a target already at 3 is Fated for 1s, then Unravels (UnmakerBehavior). Transcended: hidden while winding up.
            Attack(a, "mark_of_the_unmaker", "Mark of the Unmaker", "unmaker", range: 10f, windup: 1f, recovery: 1f, damage: 5f, accuracy: 1f, stun: 0f, strain: 3f);
            a.Cooldown = 0f;
            a.CanTranscend = true; a.TranscendStrain = 15f; a.TranscendWindupMultiplier = 1f;
        });

        var sharpshooter = Unit(c, u =>
        {
            u.DisplayName = "Sharpshooter"; u.MaxHealth = 85f; u.BaseDodge = 0.15f; u.MoveSpeed = 6f;
            u.BasicAttack = rifleShot;
            u.Actions = new List<ActionDefinition> { snipe, tracking, marking, snapshot, flicker, takeAim, retaliate, trap, skyward };
            u.ViewPrefab = viewPrefab;
        }, new Dictionary<int, System.Action<UnitDefinition>> { { 12, u => { AddActions(u, snapshot, flicker); AddActions(u, null, skyward); } } });
        // Soulseeker: a shot, then a channel in which the bullet goes on to new targets (SoulseekerBehavior, IRedirectable).
        var soulseeker = Action(c, "Soulseeker", a =>
        {
            Attack(a, "soulseeker", "Soulseeker", "soulseeker", range: 20f, windup: 0.75f, recovery: 0.3f, damage: 15f, accuracy: 1f, stun: 0.5f, strain: 7f);
            a.Cooldown = 11f;
            a.ChannelSeconds = 4f;   // at most: it ends once the redirects are spent or nothing is left to hit
            a.Params = new List<BehaviorParam> { new BehaviorParam("redirect_range", 15f), new BehaviorParam("redirect_delay", 0.25f), new BehaviorParam("max_redirects", 4f) };
        });
        var cloak = Action(c, "RefractionCloak", a =>
            SelfBuff(a, "refraction_cloak", "Refraction Cloak", "self_buff", windup: 0.4f, recovery: 0.1f, cooldown: 16f,
                new StatusSpec { Id = StatusIds.Hidden, Duration = 5f }.With(StatusFlags.Untargetable | StatusFlags.BreaksOnDamage)));
        // Destiny Closes In -> Fate Encumbers Its Prey -> Witness To The End: shots from the air (SkyShotBehavior), linked: each one
        // that lands opens the next (LinkedAbilities), usable straight after it at any target (RequiresLink).
        var witness = Action(c, "WitnessToTheEnd", a =>
        {
            Attack(a, "witness_to_the_end", "Witness To The End", "sky_shot", range: 16f, windup: 1f, recovery: 0.5f, damage: 30f, accuracy: 1f, stun: 1f, strain: 15f, heavy: true);
            a.MissingHealthDamage = 0.2f;
            a.RequiresLink = true;
        });
        var fate = Action(c, "FateEncumbersItsPrey", a =>
        {
            Attack(a, "fate_encumbers_its_prey", "Fate Encumbers Its Prey", "sky_shot", range: 16f, windup: 0.4f, recovery: 0.4f, damage: 15f, accuracy: 1f, stun: 0.5f, strain: 7f);
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Fated, Duration = 1.5f }.Mult(StatId.ActionSpeed, 0.35f) };
            a.RequiresLink = true;
            a.LinkedAbilities = new List<ActionDefinition> { witness };
        });
        var destiny = Action(c, "DestinyClosesIn", a =>
        {
            Attack(a, "destiny_closes_in", "Destiny Closes In", "sky_shot", range: 16f, windup: 0.4f, recovery: 0.4f, damage: 10f, accuracy: 1f, stun: 0.5f, strain: 5f);
            a.Cooldown = 14f;
            a.DisplaceDistance = 5f;   // flight height
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Marked, Duration = 2.5f }.Add(StatId.IncomingAccuracy, 0.25f).Add(StatId.Dodge, -0.25f) };
            a.LinkedAbilities = new List<ActionDefinition> { fate };
        });
        Grant(sharpshooter, null, flurry, pierce, extricate, unmaker, soulseeker, cloak, destiny);

        // Round AF.
        var fixation = Action(c, "DreadfulFixation", a =>
        {
            // A status spell: ROOTED for 2s, no hit roll.
            a.Id = "dreadful_fixation"; a.DisplayName = "Dreadful Fixation"; a.BehaviorId = "status_spell";
            a.Targeting = TargetType.Enemy; a.Range = 17f; a.IsRanged = true;
            a.Windup = 0.4f; a.Recovery = 1f; a.Cooldown = 10f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 10f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Rooted, Duration = 2f, AppliesTo = StatusTarget.Enemies }.With(StatusFlags.Rooted) };
        });
        var pursuit = Action(c, "CripplingPursuit", a =>
        {
            // A dash (no range was given: 6m, twice the Sharpshooter's dash), then 2s of special rounds: 30% less damage, but
            // every hit CRIPPLES for 1s (ArmsHits puts TargetStatusesOnHit on them: CripplingPursuitBehavior).
            a.Id = "crippling_pursuit"; a.DisplayName = "Crippling Pursuit"; a.BehaviorId = "crippling_pursuit";
            a.Targeting = TargetType.Position; a.Range = 6f; a.IsRanged = false;
            a.Windup = 0.3f; a.Recovery = 0f; a.Cooldown = 7f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 10f;
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.CripplingRounds, Duration = 2f }.Mult(StatId.DamageDealt, 0.7f).With(StatusFlags.ArmsHits) };
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Crippled, Duration = 1f, AppliesTo = StatusTarget.Enemies }.Mult(StatId.MoveSpeed, 0.5f).Mult(StatId.DashDistance, 0.5f).With(StatusFlags.NoDash),
            };
        });
        var mentalWeapon = Action(c, "MentalWeapon", a =>
        {
            // A shot into an ally (no hit roll): MENTAL WEAPON for 3s. Their next single-target damage fires the bullet 0.5s
            // later at that target: this ability's heavy hit (13, 0.9s stun; MentalWeaponBehavior). No range was given: 15m.
            Attack(a, "mental_weapon", "Mental Weapon", "mental_weapon", range: 15f, windup: 0.7f, recovery: 0.5f, damage: 13f, accuracy: 1f, stun: 0.9f, strain: 7f, heavy: true);
            a.Targeting = TargetType.Ally; a.CannotTargetSelf = true;
            a.Cooldown = 9f; a.StrainOnSelf = 15f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.MentalWeapon, Duration = 3f, AppliesTo = StatusTarget.Allies } };
            a.Params = new List<BehaviorParam> { new BehaviorParam("fire_delay", 0.5f) };
        });
        Grant(sharpshooter, null, fixation, pursuit, mentalWeapon);
        return sharpshooter;
    }

    // ------------------------------------------------------------------ Melee Fighter: close-range damage, very evasive, energy

    private static UnitDefinition CreateMelee(GameObject viewPrefab)
    {
        const string c = "Melee";
        var slash = Action(c, "Slash", a =>
            Attack(a, "slash", "Slash", "basic_attack", range: 1.8f, windup: 0.35f, recovery: 0.35f, damage: 8f, accuracy: 1f, stun: 0.3f, strain: 4f, melee: true));
        var rapid = Action(c, "RapidSlices", a =>
        {
            Attack(a, "rapid_slices", "Rapid Slices", "rapid_slices", range: 1.8f, windup: 0.25f, recovery: 0.2f, damage: 7f, accuracy: 1f, stun: 0.25f, strain: 4f, melee: true);
            a.StrainOnSelf = 12f;   // halved while the chain is open (RapidSlicesBehavior)
            a.IsFollowup = true;
        });
        var steady = Action(c, "SteadyStrikes", a =>
        {
            // Focused Strike's stats; Transcended (20 strain) it gets Focused Strike+'s (SteadyStrikesBehavior).
            Attack(a, "steady_strikes", "Steady Strikes", "steady_strikes", range: 1.8f, windup: 0.6f, recovery: 0.5f, damage: 16f, accuracy: 1f, stun: 0.5f, strain: 8f, melee: true);
            a.CanTranscend = true; a.TranscendStrain = 20f;   // what the old follow-up cost
        });
        var evasive = Action(c, "EvasiveStrike", a =>
        {
            Attack(a, "evasive_strike", "Evasive Strike", "basic_attack", range: 1.8f, windup: 0.45f, recovery: 0.45f, damage: 10f, accuracy: 1f, stun: 0.3f, strain: 5f, melee: true);
            a.Cooldown = 5f;
            a.SelfStatusesOnWindup = true;
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Evasive, Duration = 3f }.Add(StatId.Dodge, 0.35f) };
        });
        var trance = Action(c, "BattleTrance", a =>
        {
            SelfBuff(a, "battle_trance", "Battle Trance", "self_buff", windup: 0.3f, recovery: 0.3f, cooldown: 18f,
                new StatusSpec { Id = StatusIds.Trance, Duration = 6f, ForbidsActions = new List<string> { "wrath" } }.Mult(StatId.ActionSpeed, 1.2f));
            a.StrainOnSelf = -35f;   // relieves strain
        });
        var wrath = Action(c, "Wrath", a =>
            SelfBuff(a, "wrath", "Wrath", "self_buff", windup: 0.3f, recovery: 0.3f, cooldown: 15f,
                new StatusSpec { Id = StatusIds.Wrath, Duration = 6f, ForbidsActions = new List<string> { "block", "battle_trance" } }.Mult(StatId.StrainCost, 0f).Mult(StatId.DamageDealt, 1.4f)));
        var fatebreak = Action(c, "Fatebreak", a =>
        {
            Attack(a, "fatebreak", "Fatebreak", "fatebreak", range: 2f, windup: 1.1f, recovery: 0.7f, damage: 50f, accuracy: 1f, stun: 1.5f, strain: 30f, heavy: true, melee: true);
            a.RequiredStatus = StatusIds.Trance + "|" + StatusIds.Wrath; a.ConsumesRequiredStatus = true; a.ConsumeOnResolve = true;
            a.DisplaceDistance = 6f;   // the knockback (FatebreakBehavior)
            a.TargetStatusesDuringWindup = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Fated }.Mult(StatId.ActionSpeed, 0.35f) };
            a.ExtraCinematic = true;
        });
        var phantom = Action(c, "PhantomStrike", a =>
        {
            // Range is how far the dash reaches; the slash lands once it arrives (PhantomStrikeBehavior).
            Attack(a, "phantom_strike", "Phantom Strike", "phantom_strike", range: 7f, windup: 0.25f, recovery: 0.2f, damage: 10f, accuracy: 1f, stun: 0.3f, strain: 5f, melee: true);
            a.Cooldown = 4f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Marked, Duration = 6f }.Add(StatId.IncomingAccuracy, 0.25f).Add(StatId.Dodge, -0.25f) };
        });
        var mesmerStrike = Action(c, "MesmerStrike", a =>
            Attack(a, "mesmer_strike", "Mesmer Strike", "basic_attack", range: 2.2f, windup: 0.12f, recovery: 0.08f, damage: 6f, accuracy: 1f, stun: 0.2f, strain: 3f, melee: true));
        var mesmerize = Action(c, "Mesmerize", a =>
        {
            SelfBuff(a, "mesmerize", "Mesmerize", "mesmerize", windup: 0.1f, recovery: 0f, cooldown: 7f,
                new StatusSpec { Id = StatusIds.Mesmerized, Duration = 1.5f }.Add(StatId.Dodge, 0.6f).With(StatusFlags.Counters));   // the counter comes before any dodge
            a.LinkedAction = mesmerStrike;   // the counter's rapid strikes
        });
        var finalCut = Action(c, "FinalCut", a =>
        {
            Attack(a, "final_cut", "Final Cut", "final_cut", range: 2f, windup: 0.5f, recovery: 0.8f, damage: 30f, accuracy: 1f, stun: 1f, strain: 20f, heavy: true, melee: true);
            a.RequiredStatus = StatusIds.Trance + "|" + StatusIds.Wrath; a.ConsumesRequiredStatus = false;   // keeps it; a kill extends it (FinalCutBehavior)
            a.Cooldown = 4f;   // the trance isn't spent any more, so this keeps it from being chained
            a.ExtraCinematic = true;
        });
        var etching = Action(c, "EtchingOfVoracity", a =>
        {
            // Health for strain: pays HealthCost to start, sheds 35 strain.
            a.Id = "etching_of_voracity"; a.DisplayName = "Etching of Voracity"; a.BehaviorId = "self_buff";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 0.3f; a.Recovery = 0.5f; a.Cooldown = 0f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.HealthCost = 25f; a.StrainOnSelf = -35f;
        });
        var praa = Action(c, "PraasTruth", a =>
        {
            Attack(a, "praas_truth", "Praa's Truth", "basic_attack", range: 2f, windup: 0.7f, recovery: 0.4f, damage: 32f, accuracy: 1f, stun: 0.9f, strain: 20f, heavy: true, melee: true);
            a.StrainOnSelf = 30f; a.Cooldown = 3f;
            a.CanTranscend = true; a.TranscendStrain = 30f; a.TranscendWindupMultiplier = 0f;   // Transcended: no windup, double the strain
            a.UnravelsOverMaxStrain = true;   // usable past max strain, but then the Fighter Unravels once it lands
        });

        var prescience = Action(c, "LethalPrescience", a =>
        {
            // Asked for as 9 range: the Fighter's melee reach (as with the enemy types' strikes).
            Attack(a, "lethal_prescience", "Lethal Prescience", "basic_attack", range: 1.8f, windup: 0.9f, recovery: 0.2f, damage: 12f, accuracy: 1f, stun: 0.2f, strain: 6f, melee: true);
            a.StunnedDamageMultiplier = 3f;   // triple damage on a stunned target
        });
        var swift = Action(c, "SwiftEngagement", a =>
        {
            Attack(a, "swift_engagement", "Swift Engagement", "basic_attack", range: 1.8f, windup: 0.2f, recovery: 0.1f, damage: 15f, accuracy: 1f, stun: 0.7f, strain: 7f, melee: true);
            a.StrainOnSelf = 15f;
        });

        var cuts = Action(c, "AMillionCuts", a =>
        {
            // Phantom Strike's dash (Range is its reach), then a 2s channel of 15 cuts (FlurryBehavior). Channels can't be cancelled.
            Attack(a, "a_million_cuts", "A Million Cuts", "flurry", range: 7f, windup: 0.2f, recovery: 1f, damage: 3f, accuracy: 1f, stun: 0.2f, strain: 1f, melee: true);
            a.Cooldown = 19f; a.StrainOnSelf = 25f;
            a.ChannelSeconds = 2f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("strikes", 15f) };
        });
        var fighterPolystep = Action(c, "Polystep", a =>
        {
            // The Assassin's Polystep, 2s more cooldown.
            a.Id = "fighter_polystep"; a.DisplayName = "Polystep"; a.BehaviorId = "blink";
            a.Targeting = TargetType.Position; a.Range = 12f; a.IsRanged = false;
            a.Windup = 0.5f; a.Recovery = 0.25f; a.Cooldown = 8f;
            a.Damage = 0f; a.StunDuration = 0f;
        });
        var hunt = Action(c, "TheEndlessHunt", a =>
        {
            // Fated on the target through the long windup (as Fatebreak), then a blink to it, sight or not (HuntBehavior).
            a.Id = "the_endless_hunt"; a.DisplayName = "The Endless Hunt"; a.BehaviorId = "hunt";
            a.Targeting = TargetType.Enemy; a.Range = 50f; a.IsRanged = false; a.PiercesTerrain = true;
            a.Windup = 1.25f; a.Recovery = 0.1f; a.Cooldown = 17f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 15f;
            a.TargetStatusesDuringWindup = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Fated }.Mult(StatId.ActionSpeed, 0.35f) };
        });
        var you = Action(c, "You", a =>
        {
            // A chain onto an enemy (ChainTetherBehavior): no hit of its own. Pulled more than 5m from the Fighter for 0.1s,
            // it snaps: the enemy is yanked back and takes the damage and stun (sure to hit). Lasts 3s, snaps once.
            Attack(a, "you", "You.", "chain_tether", range: 5f, windup: 0.75f, recovery: 0.1f, damage: 6f, accuracy: 1f, stun: 0.3f, strain: 3f, melee: true);
            a.Cooldown = 14f; a.StrainOnSelf = 20f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("max_length", 5f), new BehaviorParam("snap_delay", 0.1f), new BehaviorParam("duration", 3f), new BehaviorParam("snaps", 1f), new BehaviorParam("yank_to", 0.5f) };
        });

        var fighter = Unit(c, u =>
        {
            u.DisplayName = "Fighter"; u.MaxHealth = 100f; u.BaseDodge = 0.35f; u.MoveSpeed = 5.5f; u.DashDistance = 3.5f;
            u.MaxEnergy = 0f; u.StartingEnergy = 0f;   // the Fighter runs on strain, not energy
            u.Passives = new List<string> { Passives.StrainReliefOnDodge };
            u.BasicAttack = slash;
            u.Actions = new List<ActionDefinition> { finalCut, fatebreak, praa, prescience, steady, rapid, swift, evasive, trance, wrath, etching, phantom, mesmerize };   // newer ones: Grant, below
            u.ViewPrefab = viewPrefab;
        }, new Dictionary<int, System.Action<UnitDefinition>>
        {
            { 9, u => { AddActions(u, finalCut, fatebreak); AddActions(u, trance, wrath); } },
            { 12, u => { AddActions(u, fatebreak, praa); AddActions(u, wrath, etching); } },
            { 13, u => { AddActions(u, praa, prescience); AddActions(u, rapid, swift); } },
        });
        Grant(fighter, null, cuts, fighterPolystep, hunt, you);
        return fighter;
    }

    // ------------------------------------------------------------------ Tank: durable, crowd control and disables
    // The design doc lists no Tank abilities yet; these are placeholders built from the same rules.

    private static UnitDefinition CreateTank(GameObject viewPrefab)
    {
        const string c = "Tank";
        var mace = Action(c, "MaceStrike", a =>
            Attack(a, "mace_strike", "Mace Strike", "basic_attack", range: 1.9f, windup: 0.5f, recovery: 0.5f, damage: 10f, accuracy: 1f, stun: 0.4f, strain: 5f, melee: true));
        var slam = Action(c, "ShieldSlam", a =>
        {
            Attack(a, "shield_slam", "Shield Slam", "basic_attack", range: 1.9f, windup: 0.7f, recovery: 0.6f, damage: 18f, accuracy: 1f, stun: 1.5f, strain: 20f, heavy: true, melee: true);
            a.Cooldown = 6f;
        });
        var hook = Action(c, "ChainHook", a =>
        {
            Attack(a, "chain_hook", "Chain Hook", "basic_attack", range: 9f, windup: 0.6f, recovery: 0.5f, damage: 6f, accuracy: 1f, stun: 0.8f, strain: 4f);
            a.Cooldown = 8f; a.Displace = DisplaceMode.TowardSource; a.DisplaceDistance = 7f;
        });
        var shockwave = Action(c, "Shockwave", a =>
        {
            a.Id = "shockwave"; a.DisplayName = "Shockwave"; a.BehaviorId = "area_attack";
            a.Targeting = TargetType.Self; a.Shape = AreaShape.Circle; a.AreaRadius = 3.5f; a.IsRanged = false;
            a.Windup = 0.8f; a.Recovery = 0.6f; a.Cooldown = 10f;
            a.Impact = ImpactType.Light; a.Damage = 8f; a.BaseAccuracy = 1f; a.StunDuration = 1.2f; a.StrainOnTarget = 15f;
        });
        var bash = Action(c, "Bash", a =>
        {
            a.Id = "bash"; a.DisplayName = "Bash"; a.BehaviorId = "bash";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.Range = 2.4f; a.LineWidth = 2.2f; a.IsRanged = false;
            a.Windup = 0.65f; a.Recovery = 0.4f; a.Cooldown = 5f;
            a.Impact = ImpactType.Heavy; a.Damage = 14f; a.BaseAccuracy = 1f; a.StunDuration = 0.6f; a.StrainOnTarget = 15f;
            a.DisplaceDistance = 3f;   // the push; a wall that stops it short doubles damage and stun (BashBehavior)
        });
        var brace = Action(c, "Brace", a =>
            SelfBuff(a, "brace", "Brace", "self_buff", windup: 0.3f, recovery: 0.2f, cooldown: 10f,
                new StatusSpec { Id = StatusIds.Braced, Duration = 5f }.Add(StatId.Block, 0.5f).With(StatusFlags.KeepsBlock | StatusFlags.StunImmune)));
        var headbutt = Action(c, "SubjugateHeadbutt", a =>
            Attack(a, "subjugate_headbutt", "Headbutt", "basic_attack", range: 2.2f, windup: 0f, recovery: 0f, damage: 10f, accuracy: 1f, stun: 0f, strain: 5f, melee: true));
        var subjugate = Action(c, "Subjugate", a =>
        {
            // The grab (a Heavy hit for no damage); Damage is the throw's. Headbutts and the throw: BattleSimulation.StartGrapple.
            Attack(a, "subjugate", "Subjugate", "subjugate", range: 1.8f, windup: 0.9f, recovery: 0.5f, damage: 15f, accuracy: 1f, stun: 2.5f, strain: 10f, heavy: true, melee: true);
            a.Cooldown = 8f;
            a.LinkedAction = headbutt;
            a.SelfStatusesDuringWindup = new List<StatusSpec> { UnstoppableWindup() };
        });
        var torrent = Action(c, "TorrentOfStrife", a =>
        {
            a.Id = "torrent_of_strife"; a.DisplayName = "Torrent of Strife"; a.BehaviorId = "area_attack";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.Range = 4f; a.LineWidth = 2.5f; a.IsRanged = false;
            a.Windup = 0.5f; a.Recovery = 0.6f; a.Cooldown = 5f;
            a.Impact = ImpactType.Light; a.Damage = 0f; a.BaseAccuracy = 1f; a.StunDuration = 0f; a.StrainOnTarget = 40f;
        });
        var arrival = Action(c, "BehemothsArrival", a =>
        {
            // Blink up to 9m, then slam: everyone within 3m (6 wide) is hit, stunned and lifted 3m to fall (ArrivalBehavior).
            a.Id = "behemoths_arrival"; a.DisplayName = "Behemoth's Arrival"; a.BehaviorId = "arrival";
            a.Targeting = TargetType.Position; a.Range = 9f; a.Shape = AreaShape.Circle; a.AreaRadius = 3f; a.IsRanged = false;
            a.Windup = 0.7f; a.Recovery = 0.7f; a.Cooldown = 11f;
            a.Impact = ImpactType.Heavy; a.Damage = 15f; a.BaseAccuracy = 1f; a.StunDuration = 0.9f; a.StrainOnTarget = 15f;
            a.DisplaceDistance = 3f;   // lift height
        });

        var sanctity = Action(c, "Sanctity", a =>
        {
            // A 3m x 1.5m dome around the Tank for 1.5s: allies inside are Sheltered, so projectiles and melee hits on them
            // come to the Tank instead (AuraBehavior, RedirectsHits).
            SelfBuff(a, "sanctity", "Sanctity", "aura", windup: 0.2f, recovery: 0.6f, cooldown: 12f,
                new StatusSpec { Id = StatusIds.Sanctity, Duration = 1.5f });
            a.Shape = AreaShape.Circle; a.AreaRadius = 3f; a.AreaHeight = 1.5f; a.AuraSeconds = 1.5f;
            a.AuraStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Sheltered, Duration = 1.5f, AppliesTo = StatusTarget.Allies }.With(StatusFlags.RedirectsHits) };
        });
        var ascent = Action(c, "HereticsAscent", a =>
        {
            // The grab (a Heavy hit for no damage), then up 5m with the target over 0.75s, 0.75s at the top and a 0.5s slam:
            // fall damage from the top and StunDuration on landing (AerialSlamBehavior). Asked for as 11 range: just past melee reach.
            Attack(a, "heretics_ascent", "Heretic's Ascent", "aerial_slam", range: 2.2f, windup: 0.9f, recovery: 0.4f, damage: 0f, accuracy: 1f, stun: 0.5f, strain: 10f, heavy: true, melee: true);
            a.Cooldown = 14f;
            a.DisplaceDistance = 5f;   // how high
            a.AirRiseSeconds = 0.75f; a.AirHoldSeconds = 0.75f; a.AirSlamSeconds = 0.5f;
        });

        var burden = Action(c, "CognitiveBurden", a =>
        {
            // Up to 50 of an ally's strain onto the Tank, then Burdened for 3s: an enemy's hit hands it to them (StrainBurdenBehavior).
            a.Id = "cognitive_burden"; a.DisplayName = "Cognitive Burden"; a.BehaviorId = "strain_burden";
            a.Targeting = TargetType.Ally; a.CannotTargetSelf = true; a.Range = 10f; a.IsRanged = true;
            a.Windup = 0.5f; a.Recovery = 0.5f; a.Cooldown = 8f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("transfer", 50f), new BehaviorParam("seconds", 3f) };
        });
        var banishment = Action(c, "Banishment", a =>
        {
            // A heavy punch that lifts the target 9m (LevitateBehavior): the short stun holds it at the top, then it falls.
            Attack(a, "banishment", "Banishment", "levitate", range: 8f, windup: 0.6f, recovery: 0.3f, damage: 15f, accuracy: 1f, stun: 0.5f, strain: 10f, heavy: true);
            a.Cooldown = 16f; a.StrainOnSelf = 15f;
            a.DisplaceDistance = 9f;   // how high
        });
        var sentence = Action(c, "DeathSentence", a =>
        {
            // Sight through the windup, then a channel of up to 3s dragging the target in at 4 m/s; airborne, slammed down (TelekineticPullBehavior).
            a.Id = "death_sentence"; a.DisplayName = "Death Sentence"; a.BehaviorId = "telekinetic_pull";
            a.Targeting = TargetType.Enemy; a.Range = 20f; a.IsRanged = true;
            a.Windup = 0.5f; a.Recovery = 0.4f; a.Cooldown = 16f;
            a.Impact = ImpactType.Heavy; a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 20f;
            a.ChannelSeconds = 3f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("pull_speed", 4f), new BehaviorParam("air_speed", 4f), new BehaviorParam("air_fall_damage", 2f) };
        });
        var savior = Action(c, "Savior", a =>
        {
            // Dash to an ally (Range), guarding it (+50% Block for 2s), while winding up a stomp around you that knocks enemies away (SaviorBehavior).
            a.Id = "savior"; a.DisplayName = "Savior"; a.BehaviorId = "savior";
            a.Targeting = TargetType.Ally; a.CannotTargetSelf = true; a.Range = 8f; a.IsRanged = false;
            a.Windup = 0.2f; a.Recovery = 0.3f; a.Cooldown = 12f;
            a.Shape = AreaShape.Circle; a.AreaRadius = 7f;
            a.Damage = 12f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f; a.StrainOnTarget = 6f;
            a.Displace = DisplaceMode.AwayFromSource; a.DisplaceDistance = 5f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.SaviorsGuard, Duration = 2f }.Add(StatId.Block, 0.5f) };
        });

        var counterpoise = Action(c, "Counterpoise", a =>
        {
            // A zone on the ground for 1.5s: allies inside it (the Tank too) have +100% Block (aura, AuraAtTarget).
            a.Id = "counterpoise"; a.DisplayName = "Counterpoise"; a.BehaviorId = "aura";
            a.Targeting = TargetType.Position; a.Range = 12f; a.IsRanged = false; a.Shape = AreaShape.Circle; a.AreaRadius = 5f;
            a.AuraAtTarget = true; a.AuraSeconds = 1.5f;
            a.Windup = 0.3f; a.Recovery = 0.5f; a.Cooldown = 11f; a.StrainOnSelf = 15f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.AuraStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Counterpoise, Duration = 1.5f, AppliesTo = StatusTarget.Allies }.Add(StatId.Block, 1f) };
        });
        var impel = Action(c, "Impel", a =>
        {
            // Grasp and Impel's throw (ImpelBehavior): the held ally, shielded, flies out 10 m/s and strikes the first enemy in its way.
            a.Id = "impel"; a.DisplayName = "Impel"; a.BehaviorId = "impel";
            a.Targeting = TargetType.Self; a.Range = 18f; a.IsRanged = false;
            a.Windup = 0.5f; a.Recovery = 0.4f; a.Cooldown = 0f;
            a.Impact = ImpactType.Heavy; a.Damage = 20f; a.BaseAccuracy = 1f; a.StunDuration = 1.25f; a.StrainOnTarget = 10f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("speed", 10f), new BehaviorParam("shield", 30f), new BehaviorParam("shield_seconds", 1.5f) };
        });
        var grasp = Action(c, "GraspAndImpel", a =>
        {
            // Pull an ally in and hold it for up to 2s (GraspBehavior); the throw is Impel (its LinkedAction).
            a.Id = "grasp_and_impel"; a.DisplayName = "Grasp and Impel"; a.WindupName = "Grasp"; a.BehaviorId = "grasp";
            a.Targeting = TargetType.Ally; a.CannotTargetSelf = true; a.Range = 18f; a.IsRanged = true;
            a.Windup = 0.5f; a.Recovery = 0f; a.Cooldown = 15f; a.StrainOnSelf = 15f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.LinkedAction = impel;
            a.Params = new List<BehaviorParam> { new BehaviorParam("pull_speed", 30f), new BehaviorParam("hold_seconds", 2f) };
        });
        var fissure = Action(c, "Fissure", a =>
        {
            // Stomp: a crack runs 16m along the line at 4 m/s, knocking every enemy it reaches 4m into the air (FissureBehavior).
            a.Id = "fissure"; a.DisplayName = "Fissure"; a.BehaviorId = "fissure";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 4f; a.Range = 16f; a.IsRanged = false;
            a.Windup = 0.7f; a.Recovery = 0.4f; a.Cooldown = 14f; a.StrainOnSelf = 20f;
            a.Impact = ImpactType.Heavy; a.Damage = 35f; a.BaseAccuracy = 1f; a.StunDuration = 1.5f; a.StrainOnTarget = 17f;
            a.DisplaceDistance = 4f;   // how high it knocks them
            a.Params = new List<BehaviorParam> { new BehaviorParam("speed", 4f) };
        });
        var rupture = Action(c, "Rupture", a =>
        {
            // Delayed Crush's blow, when RUPTURED runs out (StatusFlags.StrikesOnExpire).
            a.Id = "rupture"; a.DisplayName = "Rupture"; a.BehaviorId = "basic_attack";
            a.Targeting = TargetType.Enemy; a.Range = 2f; a.IsRanged = false;
            a.Windup = 0f; a.Recovery = 0f; a.Cooldown = 0f;
            a.Impact = ImpactType.Heavy; a.Damage = 25f; a.BaseAccuracy = 1f; a.StunDuration = 1.5f; a.StrainOnTarget = 12f;
        });
        var crush = Action(c, "DelayedCrush", a =>
        {
            // A strike that knocks the enemy 6m away and RUPTURES it: 1.5s later, Rupture lands on it.
            Attack(a, "delayed_crush", "Delayed Crush", "basic_attack", range: 2f, windup: 0.5f, recovery: 0.2f, damage: 0f, accuracy: 1f, stun: 0f, strain: 0f, melee: true);
            a.Cooldown = 9f; a.StrainOnSelf = 10f;
            a.Displace = DisplaceMode.AwayFromSource; a.DisplaceDistance = 6f;
            a.LinkedAction = rupture;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Ruptured, Duration = 1.5f, AppliesTo = StatusTarget.Enemies }.With(StatusFlags.StrikesOnExpire) };
        });
        var tank = Unit(c, u =>
        {
            u.DisplayName = "Tank"; u.MaxHealth = 180f; u.BaseDodge = 0.05f; u.MaxStrain = 140f; u.MoveSpeed = 5.5f;
            u.BodyRadius = 0.5f;
            u.BasicAttack = mace;
            u.Actions = new List<ActionDefinition> { slam, hook, shockwave, brace, sanctity, bash, subjugate, ascent, torrent, arrival };
            u.ViewPrefab = viewPrefab;
        }, new Dictionary<int, System.Action<UnitDefinition>>
        {
            { 9, u => AddActions(u, null, subjugate, torrent) },
            { 12, u => AddActions(u, null, arrival) },
            { 13, u => { AddActions(u, brace, sanctity); AddActions(u, subjugate, ascent); } },
        });
        Grant(tank, null, burden, banishment, sentence, savior, counterpoise, grasp, fissure, crush);
        return tank;
    }

    // ------------------------------------------------------------------ Paradigm User: backline caster, AoE and support

    private static UnitDefinition CreateParadigm(GameObject viewPrefab)
    {
        const string c = "Paradigm";
        var spark = Action(c, "Spark", a =>
            Attack(a, "spark", "Spark", "basic_attack", range: 12f, windup: 0.5f, recovery: 0.5f, damage: 8f, accuracy: 1f, stun: 0.2f, strain: 4f));
        var reconstruct = Action(c, "Reconstruct", a =>
        {
            a.Id = "reconstruct"; a.DisplayName = "Reconstruct"; a.BehaviorId = "heal_displace";
            a.Targeting = TargetType.Ally; a.Range = 10f; a.IsRanged = false;
            a.Windup = 0.7f; a.Recovery = 0.5f; a.Cooldown = 8f;
            a.Heal = 30f; a.Displace = DisplaceMode.AwayFromEnemies; a.DisplaceDistance = 4f;
            a.Damage = 0f; a.StunDuration = 0f;
        });
        var riftLine = Action(c, "RiftLine", a =>
        {
            a.Id = "rift_line"; a.DisplayName = "Rift Line"; a.BehaviorId = "area_attack";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.Range = 14f; a.LineWidth = 1.2f; a.IsRanged = true;
            a.Windup = 0.9f; a.Recovery = 0.6f; a.Cooldown = 6f;
            a.Impact = ImpactType.Light; a.Damage = 20f; a.BaseAccuracy = 1f; a.StunDuration = 0.4f; a.StrainOnTarget = 10f;
            a.PiercesTerrain = true; a.BlockPierce = 0.25f;
        });
        var stutter = Action(c, "Stutter", a =>
        {
            a.Id = "stutter"; a.DisplayName = "Stutter"; a.BehaviorId = "stutter";
            a.Targeting = TargetType.Enemy; a.Range = 12f; a.IsRanged = true;
            a.Windup = 0.1f; a.Recovery = 0.4f; a.Cooldown = 5f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnTarget = 0f;
            a.StrainOnSelf = 15f;
            a.GuardBreakSeconds = 2f;   // drops a guard and keeps Block down
        });
        var lance = Action(c, "LanceOfDestiny", a =>
        {
            a.Id = "lance_of_destiny"; a.DisplayName = "Lance of Destiny"; a.BehaviorId = "lance";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.Range = 16f; a.LineWidth = 0.8f; a.IsRanged = true;
            a.Windup = 0f; a.Recovery = 1f; a.Cooldown = 0f;
            a.Impact = ImpactType.Light; a.Damage = 10f; a.BaseAccuracy = 1f; a.StunDuration = 0.25f; a.StrainOnTarget = 8f;
            a.IsCharge = true; a.MaxChargeSeconds = 2.5f; a.ChargeStrainPerSecond = 18f;
            a.ChargeDamageMultiplier = 4f; a.ChargeStunMultiplier = 6f;   // 10 -> 40 damage, 0.25s -> 1.5s stun at full charge
        });
        var secondMind = Action(c, "SecondMind", a =>
        {
            a.Id = "second_mind"; a.DisplayName = "Second Mind"; a.BehaviorId = "status_spell";
            a.Targeting = TargetType.AnyUnit; a.CannotTargetSelf = true; a.Range = 20f; a.IsRanged = true;
            a.Windup = 0.6f; a.Recovery = 0.3f; a.Cooldown = 12f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 15f;
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Quickened, Duration = 3f, AppliesTo = StatusTarget.Allies }.Mult(StatId.ActionSpeed, 1.5f),
                new StatusSpec { Id = StatusIds.Slowed, Duration = 3f, AppliesTo = StatusTarget.Enemies }.Mult(StatId.ActionSpeed, 1f / 1.5f),
            };
        });
        var wrinkles = Action(c, "WrinklesOfReality", a =>
        {
            a.Id = "wrinkles_of_reality"; a.DisplayName = "Wrinkles of Reality"; a.BehaviorId = "teleport";
            a.Targeting = TargetType.AnyUnit; a.Range = 18f; a.DestinationRange = 10f; a.IsRanged = true;
            a.Windup = 0.3f; a.Recovery = 0.75f; a.Cooldown = 9f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 10f;
        });
        var amblivate = Action(c, "Amblivate", a =>
        {
            a.Id = "amblivate"; a.DisplayName = "Amblivate"; a.BehaviorId = "levitate";
            a.Targeting = TargetType.Enemy; a.Range = 15f; a.IsRanged = true;
            a.Windup = 0.6f; a.Recovery = 0.3f; a.Cooldown = 10f;
            a.Impact = ImpactType.Heavy; a.Damage = 0f; a.BaseAccuracy = 1f; a.StunDuration = 1.5f; a.StrainOnSelf = 15f;   // Heavy, so a windup can't shrug off the stun
            a.DisplaceDistance = 7f;   // how high it lifts them: the drop's fall damage grows with it
        });
        var cataclysm = Action(c, "Cataclysm", a =>
        {
            a.Id = "cataclysm"; a.DisplayName = "Cataclysm"; a.BehaviorId = "area_attack";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Circle; a.Range = 16f; a.AreaRadius = 4.5f; a.IsRanged = true;
            a.Windup = 3f; a.Recovery = 1.2f; a.Cooldown = 20f;
            a.Impact = ImpactType.Heavy; a.Damage = 35f; a.BaseAccuracy = 1f; a.StunDuration = 2f; a.StrainOnTarget = 30f;
            a.InterruptedByStun = true;   // a long channel: any stun breaks it
        });

        var chronosphere = Action(c, "Chronosphere", a =>
        {
            // Channeled for up to 2.5s: a 6m x 3m dome around the caster that halves enemies' action speed (AuraBehavior).
            a.Id = "chronosphere"; a.DisplayName = "Chronosphere"; a.BehaviorId = "aura";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 0.3f; a.Recovery = 1f; a.Cooldown = 18f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 40f;
            a.Shape = AreaShape.Circle; a.AreaRadius = 6f; a.AreaHeight = 3f;
            a.ChannelSeconds = 2.5f;
            a.AuraStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.TimeSlowed, Duration = 2.5f, AppliesTo = StatusTarget.Enemies }.Mult(StatId.ActionSpeed, 0.5f) };
        });

        var seal = Action(c, "RegenerationSeal", a =>
        {
            // A status spell: 50 health over 4s; a hit on the ally breaks it and stuns the attacker for 1s (BreaksOnDamage, BreakStun).
            a.Id = "regeneration_seal"; a.DisplayName = "Regeneration Seal"; a.BehaviorId = "status_spell";
            a.Targeting = TargetType.Ally; a.Range = 15f; a.IsRanged = true;
            a.Windup = 0.3f; a.Recovery = 0.5f; a.Cooldown = 10f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 10f;
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.RegenerationSeal, Duration = 4f, AppliesTo = StatusTarget.Allies, HealPerSecond = 50f / 4f, BreakStun = 1f }.With(StatusFlags.BreaksOnDamage),
            };
        });
        var inversion = Action(c, "TrueInversion", a =>
        {
            // Channeled for up to 2s: the ally is True Inverted while it lasts (strain gains become losses; ChanneledStatusBehavior).
            a.Id = "true_inversion"; a.DisplayName = "True Inversion"; a.BehaviorId = "channeled_status";
            a.Targeting = TargetType.Ally; a.Range = 10f; a.IsRanged = true;
            a.Windup = 0.3f; a.Recovery = 0f; a.Cooldown = 16f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 20f;
            a.ChannelSeconds = 2f;
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.TrueInversion, Duration = 2f, AppliesTo = StatusTarget.Allies }.With(StatusFlags.InvertsStrainGain),
            };
        });

        var trammels = Action(c, "Trammels", a =>
        {
            // An area attack whose hits root (TargetStatusesOnHit: Rooted, 2s): nothing new in code (AreaAttackBehavior).
            a.Id = "trammels"; a.DisplayName = "Trammels"; a.BehaviorId = "area_attack";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Circle; a.Range = 12f; a.AreaRadius = 4f; a.IsRanged = true;
            a.Windup = 0.4f; a.Recovery = 0.5f; a.Cooldown = 8f;
            a.Impact = ImpactType.Light; a.Damage = 14f; a.BaseAccuracy = 1f; a.StunDuration = 0f; a.StrainOnTarget = 7f;   // every attack builds strain: half its damage
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Rooted, Duration = 2f, AppliesTo = StatusTarget.Enemies }.With(StatusFlags.Rooted),
            };
        });
        var centuries = Action(c, "MinutesTurnToCenturies", a =>
        {
            // A status spell on an ally: its actions run at half speed while this winds up (TargetStatusesDuringWindup),
            // then it sheds 50 strain (a negative StrainOnTarget: StatusSpellBehavior relieves it).
            a.Id = "minutes_turn_to_centuries"; a.DisplayName = "Minutes Turn To Centuries"; a.BehaviorId = "status_spell";
            a.Targeting = TargetType.Ally; a.Range = 15f; a.IsRanged = true;
            a.Windup = 0.9f; a.Recovery = 0.2f; a.Cooldown = 11f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnTarget = -50f;
            a.TargetStatusesDuringWindup = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.TimeSlowed, Duration = 0.9f, AppliesTo = StatusTarget.Allies }.Mult(StatId.ActionSpeed, 0.5f),
            };
        });

        var paradigm = Unit(c, u =>
        {
            u.DisplayName = "Paradigm User"; u.MaxHealth = 75f; u.BaseDodge = 0.1f; u.MoveSpeed = 6f;
            u.BasicAttack = spark;
            u.Actions = new List<ActionDefinition> { reconstruct, riftLine, cataclysm, stutter, lance, chronosphere, amblivate };   // newer ones: Grant, below
            u.ViewPrefab = viewPrefab;
        }, new Dictionary<int, System.Action<UnitDefinition>>
        {
            { 9, u => AddActions(u, null, secondMind, wrinkles, amblivate) },
            { 13, u => AddActions(u, secondMind, chronosphere) },
        });
        // Summons two Wraiths beside the caster (SummonBehavior with no flight and no channel): they fight on its side.
        var wraith = CreateWraith(viewPrefab);
        var recollections = Action(c, "RecollectionsOfSelf", a =>
        {
            a.Id = "recollections_of_self"; a.DisplayName = "Recollections of Self"; a.BehaviorId = "summon";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 1.5f; a.Recovery = 0.5f; a.Cooldown = 13f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 30f;
            a.DisplaceDistance = 0f; a.ChannelSeconds = 0f;
            a.SummonUnit = wraith; a.SummonCount = 2;
            a.SummonAIStyle = SeekStrikeAI.Style;   // they fight on their own: the nearest enemy, Rend
        });
        // A status spell on an ally (or the caster): its status heals when it runs out (StatusSpec.HealOnExpire).
        var unmake = Action(c, "UnmakeTheHarm", a =>
        {
            a.Id = "unmake_the_harm"; a.DisplayName = "Unmake The Harm"; a.BehaviorId = "status_spell";
            a.Targeting = TargetType.Ally; a.Range = 10f; a.IsRanged = true;
            a.Windup = 0.2f; a.Recovery = 1f; a.Cooldown = 13f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 15f;
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = UnmakingHarm, Duration = 2f, AppliesTo = StatusTarget.Allies, HealOnExpire = 15f, HealMissingOnExpire = 0.3f,
                                 Look = new StatusLook { Name = "Unmaking the Harm", Word = "MENDING", Color = new Color(0.5f, 1f, 0.65f), CountsUp = true } },
            };
        });
        Grant(paradigm, null, seal, inversion, trammels, centuries, recollections, unmake);

        // Round AF.
        var withering = Action(c, "WitheringEnd", a =>
        {
            // A channel of decay while the target stays in sight and range: 1 damage every 0.1s and a slow (WITHERING), then,
            // run to its end, a heavy burst that stuns (sure to connect: WitheringEndBehavior). Damage is the burst's.
            Attack(a, "withering_end", "Withering End", "withering_end", range: 14f, windup: 0.2f, recovery: 0.7f, damage: 15f, accuracy: 1f, stun: 0.9f, strain: 8f, heavy: true);
            a.Cooldown = 10f; a.StrainOnSelf = 10f;
            a.ChannelSeconds = 2.5f; a.ChannelNeedsSight = true;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Withering, Duration = 2.5f, AppliesTo = StatusTarget.Enemies }.Mult(StatId.MoveSpeed, 0.6f) };
            a.Params = new List<BehaviorParam> { new BehaviorParam("tick_damage", 1f), new BehaviorParam("tick_seconds", 0.1f) };
        });
        var wildSwing = Action(c, "WildSwing", a =>
            Attack(a, "wild_swing", "Wild Swing", "basic_attack", range: 1.8f, windup: 0.45f, recovery: 0.4f, damage: 5f, accuracy: 0.6f, stun: 0f, strain: 3f, melee: true));
        var madness = Action(c, "Madness", a =>
        {
            // A status spell on anyone else: MADNESS makes them stronger and faster, but BattleSimulation.MaddenedAI plays them
            // (Maddened): their basic attack on the nearest enemy, again and again, or LinkedAction lent for as long without one.
            a.Id = "madness"; a.DisplayName = "Madness"; a.BehaviorId = "status_spell";
            a.LinkedAction = wildSwing;
            a.Targeting = TargetType.AnyUnit; a.CannotTargetSelf = true; a.Range = 10f; a.IsRanged = true;
            a.Windup = 0.5f; a.Recovery = 1f; a.Cooldown = 11f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 10f;
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Madness, Duration = 3f }.Mult(StatId.DamageDealt, 1.5f).Mult(StatId.ActionSpeed, 1.75f).Mult(StatId.MoveSpeed, 1.5f).With(StatusFlags.Maddened),
            };
        });
        var splinters = Action(c, "Splinters", a =>
        {
            // A quick light hit that lodges a SPLINTER (stacks, until Unravel): when the target Unravels, each one deals 15 and
            // adds 0.2s to the stun (SplinterBehavior).
            Attack(a, "splinters", "Splinters", "splinter", range: 16f, windup: 0.2f, recovery: 0.1f, damage: 5f, accuracy: 1f, stun: 0.1f, strain: 15f);
            a.StrainOnSelf = 5f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("unravel_damage", 15f), new BehaviorParam("unravel_stun", 0.2f) };
        });
        var domain = Action(c, "BanefulDomain", a =>
        {
            // A 9m zone at a point for 2s: 5 damage a second to enemies inside, +20% for each second it has been up. Cast again
            // while it is up, it renews the zone (same place) for 15 strain (BanefulDomainBehavior).
            a.Id = "baneful_domain"; a.DisplayName = "Baneful Domain"; a.BehaviorId = "baneful_domain";
            a.Targeting = TargetType.Position; a.Range = 17f; a.IsRanged = true;
            a.Windup = 0.7f; a.Recovery = 0.9f; a.Cooldown = 0f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 0f;
            a.Shape = AreaShape.Circle; a.AreaRadius = 9f; a.AreaHeight = 0f;
            a.AuraAtTarget = true; a.AuraSeconds = 2f; a.AuraDamagePerSecond = 5f; a.AuraDamageGrowth = 0.2f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("followup_strain", 15f) };
        });
        var mindshatter = Action(c, "Mindshatter", a =>
        {
            // A heavy hit. Transcended (+40 strain): +1% damage per point of strain on the target and on you, then you Unravel
            // (MindshatterBehavior). No range was given: 15m, as Amblivate.
            Attack(a, "mindshatter", "Mindshatter", "mindshatter", range: 15f, windup: 0.9f, recovery: 0.9f, damage: 15f, accuracy: 1f, stun: 0f, strain: 10f, heavy: true);
            a.Cooldown = 12f; a.StrainOnSelf = 10f;
            a.CanTranscend = true; a.TranscendStrain = 40f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("target_strain_bonus", 0.01f), new BehaviorParam("own_strain_bonus", 0.01f) };
        });
        var vipers = Action(c, "Vipers", a =>
        {
            // A burst of 5 homing barbs, all at once (Needlestorm's volley with no interval): 9 damage and a 0.1s stun each.
            a.Id = "vipers"; a.DisplayName = "Vipers"; a.BehaviorId = "volley";
            a.Targeting = TargetType.Self; a.IsRanged = true; a.Range = 0f;
            a.Windup = 0.7f; a.Recovery = 0.3f; a.Cooldown = 3f; a.StrainOnSelf = 15f;
            a.Impact = ImpactType.Light; a.Damage = 9f; a.BaseAccuracy = 1f; a.StunDuration = 0.1f; a.StrainOnTarget = 3f;   // per barb (as Needlestorm: every damaging ability strains)
            a.ProjectileSpeed = 7f; a.ProjectileAcceleration = 16f; a.ProjectileMaxSpeed = 26f; a.ProjectileRadius = 0.3f;
            a.ProjectileLifetime = 4f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("count", 5f), new BehaviorParam("every", 0f) };
        });
        Grant(paradigm, null, withering, splinters, domain, mindshatter);
        Grant(paradigm, null, vipers);
        sharedMadness = madness; sharedWrinkles = wrinkles; sharedSecondMind = secondMind;   // the Strategist's now (CreateStrategist)
        return paradigm;
    }

    // ------------------------------------------------------------------ Strategist: moves units about, folds them out of the world

    /// <summary>Madness and Wrinkles Of Reality: made with the Paradigm User's abilities (their assets live there), handed to the Strategist.</summary>
    private static ActionDefinition sharedMadness, sharedWrinkles, sharedSecondMind;

    private static UnitDefinition CreateStrategist(GameObject viewPrefab)
    {
        const string c = "Strategist";
        // Scepter of Tyranny: three linked abilities (ScepterBehavior, by their 'stage' param). Each opens the next as it lands,
        // usable at anyone until the Strategist starts another ability: a blink to a picked point; then haste and weakpoints;
        // then MADNESS (the Madness ability's own status and Wild Swing), after which the first goes on a short cooldown.
        System.Action<ActionDefinition> scepterStage = a =>
        {
            a.BehaviorId = "scepter";
            a.Targeting = TargetType.AnyUnit; a.CannotTargetSelf = true; a.Range = 11f; a.IsRanged = true;
            a.Windup = 0.3f; a.Recovery = 0.3f; a.Cooldown = 0f;
            a.Damage = 0f; a.StunDuration = 0f;
        };
        var insanity = Action(c, "ScepterOfInsanity", a =>
        {
            scepterStage(a);
            a.Id = "scepter_of_insanity"; a.DisplayName = "Scepter of Insanity"; a.RequiresLink = true;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Madness, Duration = 2f }.Mult(StatId.DamageDealt, 1.5f).Mult(StatId.ActionSpeed, 1.75f).Mult(StatId.MoveSpeed, 1.5f).With(StatusFlags.Maddened) };
            a.LinkedAction = sharedMadness != null ? sharedMadness.LinkedAction : null;   // Wild Swing, for a target with no basic attack
            a.Params = new List<BehaviorParam> { new BehaviorParam("stage", 2f), new BehaviorParam("final_cooldown", 2f) };
        });
        var neglect = Action(c, "ScepterOfNeglect", a =>
        {
            scepterStage(a);
            a.Id = "scepter_of_neglect"; a.DisplayName = "Scepter of Neglect"; a.RequiresLink = true;
            a.LinkedAbilities = new List<ActionDefinition> { insanity };
            a.Params = new List<BehaviorParam> { new BehaviorParam("stage", 1f), new BehaviorParam("haste", 1.5f), new BehaviorParam("haste_seconds", 1.5f), new BehaviorParam("haste_weakpoints", 2f) };
        });
        var scepter = Action(c, "ScepterOfTyranny", a =>
        {
            scepterStage(a);
            a.Id = "scepter_of_tyranny"; a.DisplayName = "Scepter of Tyranny"; a.DestinationRange = 5f;
            a.LinkedAbilities = new List<ActionDefinition> { neglect };
            a.Params = new List<BehaviorParam> { new BehaviorParam("stage", 0f) };
        });
        var chrysalis = Action(c, "SpatialChrysalis", a =>
        {
            a.Id = "spatial_chrysalis"; a.DisplayName = "Spatial Chrysalis"; a.BehaviorId = "chrysalis";
            a.Targeting = TargetType.AnyUnit; a.CannotTargetSelf = true; a.Range = 10f; a.IsRanged = true;
            a.Windup = 0.2f; a.Recovery = 0.2f; a.Cooldown = 8f; a.ChannelSeconds = 3f;
            a.Impact = ImpactType.Light; a.Damage = 0f; a.StunDuration = 0.5f;
        });
        var threshold = Action(c, "CrossBeyondThresholds", a =>
        {
            a.Id = "cross_beyond_thresholds"; a.DisplayName = "Cross Beyond Thresholds"; a.BehaviorId = "threshold";
            a.Targeting = TargetType.Position; a.Range = 27f; a.IsRanged = false;
            a.Windup = 0.3f; a.Recovery = 0.4f; a.Cooldown = 10f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.BeyondThresholds, Duration = 4f }.Mult(StatId.ActionSpeed, 1.5f) };
        });
        var stride = Action(c, "StrideInUnison", a =>
        {
            a.Id = "stride_in_unison"; a.DisplayName = "Stride In Unison"; a.BehaviorId = "stride";
            a.Targeting = TargetType.Position; a.Range = 17f; a.IsRanged = false; a.AreaRadius = 5f;
            a.Windup = 0.6f; a.Recovery = 0.2f; a.Cooldown = 12f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.CanTranscend = true; a.TranscendStrain = 15f;
        });
        var supersede = Action(c, "Supersede", a =>
        {
            // Two units, picked one after the other (SupersedeBehavior, UnitCommand.SecondTargetId).
            a.Id = "supersede"; a.DisplayName = "Supersede"; a.BehaviorId = "supersede";
            a.Targeting = TargetType.AnyUnit; a.Range = 15f; a.IsRanged = true;
            a.Windup = 0.2f; a.Recovery = 0.2f; a.Cooldown = 5f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.WeakpointsOnTarget = 1;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Hastened, Duration = 1.5f, AppliesTo = StatusTarget.Allies }.Mult(StatId.ActionSpeed, 1.5f) };
        });
        var gift = Action(c, "GiftOfThought", a =>
        {
            // Channeled for up to 2.5s: the ally is HASTENED (+50% action speed) while it lasts (ChanneledStatusBehavior).
            a.Id = "gift_of_thought"; a.DisplayName = "Gift of Thought"; a.BehaviorId = "channeled_status";
            a.Targeting = TargetType.Ally; a.CannotTargetSelf = true; a.Range = 15f; a.IsRanged = true;
            a.Windup = 0.3f; a.Recovery = 0f; a.Cooldown = 10f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 15f;
            a.ChannelSeconds = 2.5f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Hastened, Duration = 2.5f, AppliesTo = StatusTarget.Allies }.Mult(StatId.ActionSpeed, 1.5f) };
        });
        var pressure = Action(c, "PressurePoints", a =>
        {
            a.Id = "pressure_points"; a.DisplayName = "Pressure Points"; a.BehaviorId = "pressure_points";
            a.Targeting = TargetType.Enemy; a.Range = 15f; a.IsRanged = true;
            a.Windup = 0.3f; a.Recovery = 0.2f; a.Cooldown = 7f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.DisplaceDistance = 6f; a.BreaksWeakpoints = 2;
        });
        // Makina: constructs the Strategist brings in, which act at once (summon_makina: their LinkedAction, no windup).
        ActionDefinition crashDown, massacre;
        var monolith = CreateMonolith(viewPrefab, out crashDown);
        var hedron = CreateHedron(viewPrefab, out massacre);
        var monolithCall = Action(c, "TermoulsMonolith", a =>
        {
            a.Id = "termouls_monolith"; a.DisplayName = "Termoul's Monolith"; a.BehaviorId = "summon_makina";
            a.Targeting = TargetType.Position; a.Range = 15f; a.IsRanged = false; a.Shape = AreaShape.Circle; a.AreaRadius = 5f;   // the crash's circle, for aiming
            a.Windup = 0.75f; a.Recovery = 1f; a.Cooldown = 13f; a.StrainOnSelf = 30f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.SummonUnit = monolith; a.LinkedAction = crashDown;
            a.Params = new List<BehaviorParam> { new BehaviorParam("spawn_ahead", 0f) };
        });
        var hedronCall = Action(c, "KarraermsHedron", a =>
        {
            a.Id = "karraerms_hedron"; a.DisplayName = "Karraerm's Hedron"; a.BehaviorId = "summon_makina";
            a.Targeting = TargetType.Position; a.Range = 8f; a.IsRanged = false; a.Shape = AreaShape.Line; a.LineWidth = 1.5f;   // Massacre's line, for aiming
            a.Windup = 0.5f; a.Recovery = 1f; a.Cooldown = 15f; a.StrainOnSelf = 40f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.SummonUnit = hedron; a.LinkedAction = massacre;
            a.Params = new List<BehaviorParam> { new BehaviorParam("spawn_ahead", 1.5f) };
        });
        ActionDefinition outburst;
        var stellation = CreateStellation(viewPrefab, out outburst);
        var convextion = Action(c, "SchalysConvextion", a =>
        {
            a.Id = "schalys_convextion"; a.DisplayName = "Schaly's Convextion"; a.BehaviorId = "summon_makina";
            a.Targeting = TargetType.Position; a.Range = 15f; a.IsRanged = false; a.Shape = AreaShape.Circle; a.AreaRadius = 6f;   // Outburst's burst, for aiming
            a.Windup = 0.5f; a.Recovery = 1f; a.Cooldown = 16f; a.StrainOnSelf = 30f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.SummonUnit = stellation; a.LinkedAction = outburst;
            a.Params = new List<BehaviorParam> { new BehaviorParam("spawn_ahead", 0f) };
        });
        var infinite = CreateInfinite(viewPrefab);
        var perfection = Action(c, "MongeAmperesPerfection", a =>
        {
            // The Infinite appears at the point (summon_makina, no ability of its own at once: its touch is always on).
            a.Id = "monge_amperes_perfection"; a.DisplayName = "Monge-Ampère's Perfection"; a.BehaviorId = "summon_makina";
            a.Targeting = TargetType.Position; a.Range = 15f; a.IsRanged = false;
            a.Windup = 0.5f; a.Recovery = 1f; a.Cooldown = 16f; a.StrainOnSelf = 35f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.SummonUnit = infinite; a.LinkedAction = null;
            a.Params = new List<BehaviorParam> { new BehaviorParam("spawn_ahead", 0f) };
        });
        var mindmeld = Action(c, "Mindmeld", a =>
        {
            // An ally's debuffs (not a stun) are gone and its recovery is over (MindmeldBehavior).
            a.Id = "mindmeld"; a.DisplayName = "Mindmeld"; a.BehaviorId = "mindmeld";
            a.Targeting = TargetType.Ally; a.CannotTargetSelf = true; a.Range = 14f; a.IsRanged = true;
            a.Windup = 0.1f; a.Recovery = 0.8f; a.Cooldown = 10f;
            a.Damage = 0f; a.StunDuration = 0f;
        });
        var displacement = Action(c, "TheoryOfDisplacement", a =>
        {
            // Two units, picked one after the other, shoved toward each other; Transcended, apart (DisplacementBehavior).
            a.Id = "theory_of_displacement"; a.DisplayName = "Theory Of Displacement"; a.BehaviorId = "displacement";
            a.Targeting = TargetType.AnyUnit; a.Range = 15f; a.IsRanged = true;
            a.Windup = 0.3f; a.Recovery = 0.4f; a.Cooldown = 8f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.DisplaceDistance = 6f;
            a.CanTranscend = true; a.TranscendStrain = 5f;
        });
        // Its works: a reflecting shield, a slow composition that explodes when displaced, an axis that turns harm into strain,
        // and a wall.
        var reflection = Action(c, "WrathfulReflection", a =>
        {
            a.Id = "wrathful_reflection"; a.DisplayName = "Wrathful Reflection"; a.BehaviorId = "reflect_shield";
            a.Targeting = TargetType.Ally; a.Range = 15f; a.IsRanged = true; a.PiercesTerrain = true;
            a.Windup = 0.2f; a.Recovery = 0.3f; a.Cooldown = 16f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.WrathfulReflection, Duration = 3f, Shield = 35f, ReflectShare = 0.5f, ReflectDelay = 0.25f, AppliesTo = StatusTarget.Allies,
                                 Look = new StatusLook { Name = "Wrathful Reflection", Word = "REFLECTION", Color = new Color(1f, 0.45f, 0.3f) } },
            };
        });
        var composition = CreateComposition(viewPrefab);
        var compositions = Action(c, "CompositionsOfDestruction", a =>
        {
            a.Id = "compositions_of_destruction"; a.DisplayName = "Compositions of Destruction"; a.BehaviorId = "composition";
            a.Targeting = TargetType.Position; a.Range = 24f; a.IsRanged = true; a.PiercesTerrain = true;
            a.Windup = 0.7f; a.Recovery = 0.1f; a.Cooldown = 8f;
            a.Impact = ImpactType.Light; a.Damage = 18f; a.BaseAccuracy = 1f; a.StunDuration = 0.8f;
            a.SummonUnit = composition;
            a.Params = new List<BehaviorParam>
            {
                new BehaviorParam("speed", 3f), new BehaviorParam("impact_radius", 2f), new BehaviorParam("blast_radius", 8f),
                new BehaviorParam("blast_delay", 0.5f), new BehaviorParam("lifetime", 8f),
            };
        });
        var axis = Action(c, "StrangeAxis", a =>
        {
            // A 6m zone at the point for 2.5s: damage on anyone inside takes no health, 75% of it comes as strain instead.
            a.Id = "strange_axis"; a.DisplayName = "Strange Axis"; a.BehaviorId = "aura";
            a.Targeting = TargetType.Position; a.Range = 12f; a.IsRanged = true; a.PiercesTerrain = true;
            a.Windup = 0.5f; a.Recovery = 0.7f; a.Cooldown = 12f; a.StrainOnSelf = 10f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.Shape = AreaShape.Circle; a.AreaRadius = 6f; a.AuraSeconds = 2.5f; a.AuraAtTarget = true;
            a.AuraStatuses = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.StrangeAxis, Duration = 2.5f, DamageAsStrain = 0.75f, AppliesTo = StatusTarget.Any,
                                 Look = new StatusLook { Name = "Strange Axis", Word = "AXIS", Color = new Color(0.75f, 0.55f, 1f) } },
            };
        });
        var obstruction = Action(c, "Obstruction", a =>
        {
            a.Id = "obstruction"; a.DisplayName = "Obstruction"; a.BehaviorId = "wall";
            a.Targeting = TargetType.Position; a.Range = 16f; a.IsRanged = true; a.PiercesTerrain = true;
            a.Windup = 0.5f; a.Recovery = 0.6f; a.Cooldown = 14f; a.StrainOnSelf = 10f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Crippled, Duration = 1.5f, AppliesTo = StatusTarget.Enemies }.Mult(StatId.MoveSpeed, 0.5f).Mult(StatId.DashDistance, 0.5f).With(StatusFlags.NoDash),
            };
            a.Params = new List<BehaviorParam> { new BehaviorParam("length", 10f), new BehaviorParam("height", 5f), new BehaviorParam("seconds", 4f), new BehaviorParam("thickness", 0.6f) };
        });
        var strategist = Unit(c, u =>
        {
            u.DisplayName = "Strategist"; u.MaxHealth = 90f; u.MaxStrain = 75f; u.BaseDodge = 0.1f; u.MoveSpeed = 4f;
            u.MaxEnergy = 0f; u.StartingEnergy = 0f;
            u.BasicAttack = scepter;
            u.Actions = new List<ActionDefinition> { chrysalis, threshold, supersede, sharedWrinkles, stride, pressure, sharedMadness, sharedSecondMind, monolithCall, hedronCall, convextion, gift, perfection, mindmeld, displacement };
            u.Actions.RemoveAll(x => x == null);
            u.Passives = new List<string> { StrategistPassives.ConscienceFlows };
            u.ViewPrefab = viewPrefab;
        });
        Grant(strategist, null, monolithCall, hedronCall, convextion, gift, perfection, mindmeld, displacement);   // an asset made before them gets them too
        Grant(strategist, null, reflection, compositions, axis, obstruction);
        if (!strategist.Passives.Contains(StrategistPassives.ConscienceFlows)) { strategist.Passives.Add(StrategistPassives.ConscienceFlows); CombatTestSceneBuilder.MarkDirty(strategist); }
        return strategist;
    }

    /// <summary>Compositions of Destruction's projectile: a small unit that does nothing by itself (InertAI; CompositionState
    /// moves it). Enemies can't target it, so only its own side's displacements reach it.</summary>
    private static UnitDefinition CreateComposition(GameObject viewPrefab)
    {
        return Unit("Composition", u =>
        {
            u.DisplayName = "Composition"; u.MaxHealth = 1f; u.MaxStrain = 100f; u.BaseDodge = 0f; u.MoveSpeed = 0f;
            u.BodyRadius = 0.3f; u.BodyHeight = 0.8f; u.StrainRecoveryPerSecond = 0f;
            u.MaxEnergy = 0f; u.StartingEnergy = 0f;
            u.BasicAttack = null;
            u.Actions = new List<ActionDefinition>();
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>The Monolith: a Makina that only crashes down. Its strain climbs on its own; at 50 it breaks.</summary>
    private static UnitDefinition CreateMonolith(GameObject viewPrefab, out ActionDefinition crash)
    {
        const string c = "Monolith";
        var crashDown = Action(c, "CrashDown", a =>
        {
            // Up over the windup, then down hard at the point (CrashDownBehavior); its entrance drops it from the sky.
            a.Id = "crash_down"; a.DisplayName = "Crash Down"; a.BehaviorId = "crash_down";
            a.Targeting = TargetType.Position; a.Range = 10f; a.IsRanged = false; a.Shape = AreaShape.Circle; a.AreaRadius = 5f;
            a.Windup = 0.75f; a.Recovery = 2f; a.Cooldown = 0f; a.StrainOnSelf = 10f;
            a.Impact = ImpactType.Heavy; a.Damage = 20f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f; a.StrainOnTarget = 10f;
            a.DisplaceDistance = 1.5f;   // how high it knocks the enemies it stuns
            a.Params = new List<BehaviorParam> { new BehaviorParam("height", 5f), new BehaviorParam("fall_seconds", 0.2f), new BehaviorParam("drop_from", 10f) };
        });
        crash = crashDown;
        return Unit(c, u =>
        {
            u.DisplayName = "The Monolith"; u.Makina = true; u.MaxHealth = 30f; u.MaxStrain = 50f; u.StrainPerSecond = 2f;
            u.StrainRecoveryPerSecond = 0f; u.BaseDodge = 0f; u.MoveSpeed = 0f; u.BodyRadius = 0.6f;
            u.MaxEnergy = 0f; u.StartingEnergy = 0f;
            u.BasicAttack = null;
            u.Actions = new List<ActionDefinition> { crashDown };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>The Hedron: a Makina that charges through enemies (Massacre) or blinks and pulls them in (Omen).</summary>
    private static UnitDefinition CreateHedron(GameObject viewPrefab, out ActionDefinition charge)
    {
        const string c = "Hedron";
        var massacre = Action(c, "Massacre", a =>
        {
            a.Id = "massacre"; a.DisplayName = "Massacre"; a.BehaviorId = "massacre";
            a.Targeting = TargetType.Position; a.Range = 8f; a.IsRanged = false; a.Shape = AreaShape.Line; a.LineWidth = 1.5f;
            a.Windup = 0.5f; a.Recovery = 2f; a.Cooldown = 0f; a.StrainOnSelf = 10f;
            a.Impact = ImpactType.Light; a.Damage = 15f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f; a.StrainOnTarget = 7f;
        });
        var omen = Action(c, "Omen", a =>
        {
            // Up over the windup, then a blink to the point; enemies around it are pulled in and stunned (OmenBehavior).
            a.Id = "omen"; a.DisplayName = "Omen"; a.BehaviorId = "omen";
            a.Targeting = TargetType.Position; a.Range = 20f; a.IsRanged = false; a.Shape = AreaShape.Circle; a.AreaRadius = 7f;
            a.Windup = 0.5f; a.Recovery = 1f; a.Cooldown = 0f;
            a.Impact = ImpactType.Light; a.Damage = 0f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f;
            a.Displace = DisplaceMode.TowardSource; a.DisplaceDistance = 7f;
        });
        charge = massacre;
        return Unit(c, u =>
        {
            u.DisplayName = "The Hedron"; u.Makina = true; u.MaxHealth = 25f; u.MaxStrain = 60f; u.StrainPerSecond = 2f;
            u.StrainRecoveryPerSecond = 0f; u.BaseDodge = 0f; u.MoveSpeed = 0f; u.BodyRadius = 0.5f;
            u.MaxEnergy = 0f; u.StartingEnergy = 0f;
            u.BasicAttack = null;
            u.Actions = new List<ActionDefinition> { massacre, omen };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>The Stellation: a Makina that wears down and slows the enemies around it (Dereliction, always on) and dashes
    /// in to pin them in place (Outburst).</summary>
    private static UnitDefinition CreateStellation(GameObject viewPrefab, out ActionDefinition burst)
    {
        const string c = "Stellation";
        var dereliction = Action(c, "Dereliction", a =>
        {
            // Always on: a 6m dome around it, 10 damage a second and 30% slower movement for the enemies inside (InnatePassive aura).
            a.Id = "dereliction"; a.DisplayName = "Dereliction"; a.BehaviorId = "aura";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.InnatePassive = true;
            a.Shape = AreaShape.Circle; a.AreaRadius = 6f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.AuraDamagePerSecond = 10f;
            a.AuraStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Dereliction, AppliesTo = StatusTarget.Enemies }.Mult(StatId.MoveSpeed, 0.7f) };
        });
        var outburst = Action(c, "Outburst", a =>
        {
            // A dash to the point, then a burst around it that always connects and IMMOBILIZES (OutburstBehavior).
            a.Id = "outburst"; a.DisplayName = "Outburst"; a.BehaviorId = "outburst";
            a.Targeting = TargetType.Position; a.Range = 8f; a.IsRanged = false; a.Shape = AreaShape.Circle; a.AreaRadius = 6f;
            a.Windup = 0.5f; a.Recovery = 1.5f; a.Cooldown = 0f; a.StrainOnSelf = 10f;
            a.Impact = ImpactType.Light; a.Damage = 0f; a.BaseAccuracy = 1f; a.StunDuration = 0f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Immobilized, Duration = 0.75f, AppliesTo = StatusTarget.Enemies }.With(StatusFlags.Rooted) };
        });
        burst = outburst;
        return Unit(c, u =>
        {
            u.DisplayName = "The Stellation"; u.Makina = true; u.MaxHealth = 45f; u.MaxStrain = 30f; u.StrainPerSecond = 2f;
            u.StrainRecoveryPerSecond = 0f; u.BaseDodge = 0f; u.MoveSpeed = 0f; u.BodyRadius = 0.5f;
            u.MaxEnergy = 0f; u.StartingEnergy = 0f;
            u.BasicAttack = null;
            u.Actions = new List<ActionDefinition> { outburst, dereliction };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>The Infinite: a Makina that swallows what touches it and spits it back out (Imperfect Apotheosis, always on),
    /// and calls enemies to it (Beckon).</summary>
    private static UnitDefinition CreateInfinite(GameObject viewPrefab)
    {
        const string c = "Infinite";
        var apotheosis = Action(c, "ImperfectApotheosis", a =>
        {
            // Always on (InnatePassive, no dome: ApotheosisBehavior.OnInnateTick). Range is the touch range between bodies,
            // DisplaceDistance how far it tosses them; the toss is the hit (heavy, its stun).
            a.Id = "imperfect_apotheosis"; a.DisplayName = "Imperfect Apotheosis"; a.BehaviorId = "apotheosis";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.InnatePassive = true;
            a.Range = 0.5f; a.AreaRadius = 0f; a.DisplaceDistance = 4f;
            a.Impact = ImpactType.Heavy; a.Damage = 24f; a.BaseAccuracy = 1f; a.StunDuration = 1f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("pull_seconds", 0.15f), new BehaviorParam("void_seconds", 1f) };
        });
        var beckon = Action(c, "Beckon", a =>
        {
            // The enemy walks toward The Infinite for 1.5s the next time it can act (BeckonBehavior, BattleSimulation.Compel.cs).
            a.Id = "beckon"; a.DisplayName = "Beckon"; a.BehaviorId = "beckon";
            a.Targeting = TargetType.Enemy; a.Range = 17f; a.IsRanged = true;
            a.Windup = 0f; a.Recovery = 1.5f; a.Cooldown = 0f; a.StrainOnSelf = 10f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("walk_seconds", 1.5f) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "The Infinite"; u.Makina = true; u.MaxHealth = 25f; u.MaxStrain = 60f; u.StrainPerSecond = 2f;
            u.StrainRecoveryPerSecond = 0f; u.BaseDodge = 0f; u.MoveSpeed = 0f; u.BodyRadius = 0.6f;
            u.MaxEnergy = 0f; u.StartingEnergy = 0f;
            u.BasicAttack = null;
            u.Actions = new List<ActionDefinition> { beckon, apotheosis };
            u.ViewPrefab = viewPrefab;
        });
    }

    // ------------------------------------------------------------------ Duelist: opens weakpoints, darts in and out

    private static UnitDefinition CreateDuelist(GameObject viewPrefab)
    {
        const string c = "Duelist";
        var blade = Action(c, "FiniteBlade", a =>
        {
            Attack(a, "finite_blade", "Finite Blade", "basic_attack", range: 1.5f, windup: 0.3f, recovery: 0.1f, damage: 14f, accuracy: 1f, stun: 0.2f, strain: 7f, melee: true);
            a.WeakpointsOnTarget = 1;
        });
        var incoherency = Action(c, "Incoherency", a =>
        {
            Attack(a, "incoherency", "Incoherency", "basic_attack", range: 1.5f, windup: 0.1f, recovery: 0.1f, damage: 9f, accuracy: 1f, stun: 0.75f, strain: 15f, melee: true);
            a.Cooldown = 4f; a.WeakpointsOnTarget = 1;
        });
        var gouge = Action(c, "Gouge", a =>
        {
            // A dash down a line that hits everyone on it (GougeBehavior); each hit breaks one weakpoint, from any side.
            a.Id = "gouge"; a.DisplayName = "Gouge"; a.BehaviorId = "gouge";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 1.5f; a.Range = 5f; a.IsRanged = false;
            a.Windup = 0.4f; a.Recovery = 0.1f; a.Cooldown = 6f;
            a.Impact = ImpactType.Light; a.Damage = 15f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f; a.StrainOnTarget = 7f;
            a.BreaksWeakpoints = 1;
        });
        var severance = Action(c, "RecursiveSeverance", a =>
        {
            Attack(a, "recursive_severance", "Recursive Severance", "recursive_severance", range: 2f, windup: 0.3f, recovery: 0.3f, damage: 11f, accuracy: 1f, stun: 0.4f, strain: 5f, melee: true);
            a.StrainOnSelf = 5f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("amp", 0.25f) };
            a.LinkedAbilities = new List<ActionDefinition> { a };   // linked to itself: each use in a row hits harder
        });
        var graze = Action(c, "GrazeThePrecipice", a =>
        {
            a.Id = "graze_the_precipice"; a.DisplayName = "Graze The Precipice"; a.BehaviorId = "graze";
            a.Targeting = TargetType.Position; a.Range = 7f; a.IsRanged = false;
            a.Windup = 0.1f; a.Recovery = 0.2f; a.Cooldown = 11f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.WeakpointsOnSelf = 4;
        });
        var rebuttal = Action(c, "UnsignedRebuttal", a =>
        {
            // The Duelist's Block (its Block slot): no cooldown; Transcended, no windup but a 4s cooldown.
            a.Id = "unsigned_rebuttal"; a.DisplayName = "Unsigned Rebuttal"; a.BehaviorId = "parry";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 0.5f; a.Recovery = 0.5f; a.Cooldown = 0f;
            a.CanTranscend = true; a.TranscendStrain = 0f; a.TranscendWindupMultiplier = 0f; a.TranscendCooldown = 4f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("window", 0.25f), new BehaviorParam("strain_relief", 15f), new BehaviorParam("followup_seconds", 1.5f) };
        });
        var summation = Action(c, "Summation", a =>
        {
            a.Id = "summation"; a.DisplayName = "Summation"; a.BehaviorId = "summation";
            a.Targeting = TargetType.Enemy; a.Range = 6f; a.IsRanged = false;   // the dash to it
            a.Windup = 0.1f; a.Recovery = 0.5f; a.Cooldown = 10f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.WeakpointsOnTarget = 4; a.WeakpointSeconds = 3f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Fated, Duration = 3f }.Mult(StatId.ActionSpeed, 0.35f) };
        });
        var monostep = Action(c, "Monostep", a =>
        {
            a.Id = "monostep"; a.DisplayName = "Monostep"; a.BehaviorId = "quick_dash";
            a.Targeting = TargetType.Position; a.Range = 4f; a.IsRanged = false;
            a.Windup = 0.1f; a.Recovery = 0.2f; a.Cooldown = 3f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Monostep, Duration = 1f }.Mult(StatId.MoveSpeed, 1.75f) };
        });
        var demise = Action(c, "ImpendingDemise", a =>
        {
            Attack(a, "impending_demise", "Impending Demise", "basic_attack", range: 1.5f, windup: 0.2f, recovery: 0.2f, damage: 18f, accuracy: 1f, stun: 0.2f, strain: 9f, melee: true);
            a.Cooldown = 9f; a.WeakpointsOnTarget = 2;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Fated, Duration = 2f }.Mult(StatId.ActionSpeed, 0.35f) };
        });
        var duet = Action(c, "ADuet", a =>
        {
            Attack(a, "a_duet", "A Duet", "duet", range: 6f, windup: 0.6f, recovery: 0.2f, damage: 13f, accuracy: 1f, stun: 0.5f, strain: 6f, melee: true);
            a.Cooldown = 4f;
        });
        // The next ability within 4s has no windup (a status its next ability spends: StatusFlags.SpentOnAbility).
        var steady = Action(c, "ClearAndSteady", a =>
            SelfBuff(a, "clear_and_steady", "Clear and Steady", "self_buff", windup: 0.5f, recovery: 0f, cooldown: 10f, NextAbilities(StatusIds.ClearAndSteady, 4f, 1, ActionStat.Windup,
                new StatusLook { Name = "Clear and Steady", Word = "STEADY", Color = new Color(0.6f, 0.9f, 1f), Important = true })));
        var feint = Action(c, "Feint", a =>
        {
            // A feint: the target Blocks at once, or takes 25 strain if it can't act or can't Block (FeintBehavior).
            a.Id = "feint"; a.DisplayName = "Feint"; a.BehaviorId = "feint";
            a.Targeting = TargetType.Enemy; a.Range = 2.5f; a.IsRanged = false;
            a.Windup = 0.3f; a.Recovery = 0.4f; a.Cooldown = 8f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("strain", 25f) };
        });
        var intention = Action(c, "ThirdIntention", a =>
            SelfBuff(a, "third_intention", "Third Intention", "self_buff", windup: 0.7f, recovery: 0.1f, cooldown: 14f, NextAbilities(StatusIds.Intention, 2f, 2, ActionStat.Recovery,
                new StatusLook { Name = "Intention", Word = "INTENTION", Color = new Color(1f, 0.8f, 0.45f), Important = true })));
        var breakthrough = Action(c, "Breakthrough", a =>
        {
            Attack(a, "breakthrough", "Breakthrough", "area_attack", range: 6f, windup: 0.6f, recovery: 0.4f, damage: 17f, accuracy: 1f, stun: 0.5f, strain: 0f, heavy: true, melee: true);
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 1.2f;
            a.Cooldown = 7f;
        });
        var contempt = Action(c, "Contempt", a =>
        {
            a.Id = "contempt"; a.DisplayName = "Contempt"; a.BehaviorId = "contempt";
            a.Targeting = TargetType.Enemy; a.Range = 9f; a.IsRanged = false;
            a.Windup = 0.6f; a.Recovery = 0.5f; a.Cooldown = 9f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Immobilized, Duration = 1f, AppliesTo = StatusTarget.Enemies }.With(StatusFlags.Rooted) };
            a.Params = new List<BehaviorParam> { new BehaviorParam("nemesis_duration", 1.5f) };
        });
        var countersign = Action(c, "Countersign", a =>
        {
            // No range was given: 12m.
            a.Id = "countersign"; a.DisplayName = "Countersign"; a.BehaviorId = "countersign";
            a.Targeting = TargetType.Enemy; a.Range = 12f; a.IsRanged = true; a.PiercesTerrain = true;
            a.Windup = 0.3f; a.Recovery = 0.3f; a.Cooldown = 10f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("seconds", 3f) };
        });
        // Opening Theorem -> Conjecture: the theorem's landing opens the conjecture for a moment (SelfStatuses + RequiredStatus);
        // FollowUps brings it along.
        var conjecture = Action(c, "Conjecture", a =>
        {
            a.Id = "conjecture"; a.DisplayName = "Conjecture"; a.BehaviorId = "conjecture";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 1.5f; a.Range = 9f; a.IsRanged = false;
            a.Windup = 0.6f; a.Recovery = 0.6f; a.Cooldown = 0f;
            a.Impact = ImpactType.Light; a.Damage = 10f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f; a.StrainOnTarget = 5f;
            a.BreaksWeakpoints = 1;   // each slash, from any side
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Fated, Duration = 1f }.Mult(StatId.ActionSpeed, 0.35f) };
            a.RequiredStatus = StatusIds.ConjectureReady; a.ConsumesRequiredStatus = true;
            a.Params = new List<BehaviorParam> { new BehaviorParam("slash_interval", 0.2f) };
        });
        var theorem = Action(c, "OpeningTheorem", a =>
        {
            Attack(a, "opening_theorem", "Opening Theorem", "opening_theorem", range: 6f, windup: 0.3f, recovery: 0.3f, damage: 9f, accuracy: 1f, stun: 0.3f, strain: 5f, heavy: true, melee: true);
            a.Cooldown = 7f;
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.ConjectureReady, Duration = 0.3f + 1.5f, Look = new StatusLook { Hidden = true } } };   // its recovery, then 1.5s
            a.FollowUps = new List<ActionDefinition> { conjecture };
            a.Params = new List<BehaviorParam> { new BehaviorParam("bound_height", 2f), new BehaviorParam("bound_range", 3f), new BehaviorParam("bound_seconds", 0.35f) };
        });
        var vindication = Action(c, "Vindication", a =>
        {
            // HASTE for a moment (x2 action speed), and a blink to the far side of its NEMESIS within Range (VindicationBehavior).
            a.Id = "vindication"; a.DisplayName = "Vindication"; a.BehaviorId = "vindication";
            a.Targeting = TargetType.Self; a.Range = 11f; a.IsRanged = false;
            a.Windup = 0.1f; a.Recovery = 0f; a.Cooldown = 9f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Hastened, Duration = 0.75f }.Mult(StatId.ActionSpeed, 2f) };
        });
        var quell = Action(c, "QuellTheUproar", a =>
        {
            // Enemies within AreaRadius: QUELLED (75% slower movement) and pushed away, its NEMESIS only slowed (QuellBehavior).
            a.Id = "quell_the_uproar"; a.DisplayName = "Quell The Uproar"; a.BehaviorId = "quell";
            a.Targeting = TargetType.Self; a.Shape = AreaShape.Circle; a.AreaRadius = 6f; a.Range = 6f; a.IsRanged = false;
            a.Windup = 0.4f; a.Recovery = 0.3f; a.Cooldown = 10f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.Displace = DisplaceMode.AwayFromSource; a.DisplaceDistance = 7f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Quelled, Duration = 3f, AppliesTo = StatusTarget.Enemies }.Mult(StatId.MoveSpeed, 0.25f) };
        });
        var duelist = Unit(c, u =>
        {
            u.DisplayName = "Duelist"; u.MaxHealth = 75f; u.MaxStrain = 75f; u.BaseDodge = 0.3f; u.MoveSpeed = 8f;
            u.MaxEnergy = 0f; u.StartingEnergy = 0f;
            u.BasicAttack = blade;
            u.Universal = rebuttal;   // its Block: kept by EnsureUniversal (TakesBlockSlot)
            u.Actions = new List<ActionDefinition> { incoherency, gouge, graze, severance, summation, monostep, demise, duet, steady, theorem, vindication, quell };
            u.Passives = new List<string> { Passives.KarranosSigil };
            u.ViewPrefab = viewPrefab;
        });
        Grant(duelist, null, monostep, demise, duet, steady, theorem, vindication, quell);   // an asset made before them gets them too
        Grant(duelist, null, feint, intention, breakthrough, contempt, countersign);
        return duelist;
    }

    // ------------------------------------------------------------------ Forsaken: two forms

    /// <summary>How a straight projectile leaves: no spread, level (with ProjectileHoming None: no homing).</summary>
    private static List<BehaviorParam> Straight()
    {
        return new List<BehaviorParam>
        {
            new BehaviorParam("launch_spread", 0f), new BehaviorParam("launch_min_pitch", -89f),
        };
    }

    /// <summary>
    /// The Forsaken (ForsakenAbilities.cs): Composed, a slumped caster; at maximum Strain Entropy Beast casts NEUROSIS and
    /// it is Diverged, a four-armed beast, until its Strain runs out and REGRESSION brings it back. Its first four abilities
    /// each have a Diverged form (ActionDefinition.DivergedVersion); the second set (ForsakenPsycheAbilities.cs) adds three
    /// more pairs and abilities of one form only, all learnable. Target strain wasn't given for its damaging
    /// abilities; every damaging ability strains (Phase 2's rule), so they have a little.
    /// </summary>
    public static UnitDefinition CreateForsaken(GameObject viewPrefab)
    {
        const string c = "Forsaken";
        // Divulge / Devour: the basic attack.
        var devour = Action(c, "Devour", a =>
        {
            Attack(a, "devour", "Devour", "basic_attack", range: 2f, windup: 0.2f, recovery: 0.2f, damage: 19f, accuracy: 1f, stun: 0.5f, strain: 10f, heavy: true, melee: true);
            a.HysteriaOnUse = 1;
            a.Form = FormLock.Diverged;
        });
        var divulge = Action(c, "Divulge", a =>
        {
            Attack(a, "divulge", "Divulge", "projectile_shot", range: 15f, windup: 0.4f, recovery: 0.3f, damage: 14f, accuracy: 1f, stun: 0.5f, strain: 5f);
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 1f;   // aimed as a direction, its path shown (Pierce The Veil's indicator)
            a.ProjectileSpeed = 10f; a.ProjectileAcceleration = 0f; a.ProjectileMaxSpeed = 10f; a.ProjectileRadius = 0.5f; a.ProjectileLifetime = 1.5f;   // 15m at 10 m/s
            a.Params = Straight(); a.ProjectileHoming = ProjectileHoming.None;
            a.DivergedVersion = devour;
        });
        // Overcompute / Repress.
        var repress = Action(c, "Repress", a =>
        {
            Attack(a, "repress", "Repress", "area_attack", range: 7f, windup: 0.3f, recovery: 0.3f, damage: 16f, accuracy: 1f, stun: 0.5f, strain: 8f, heavy: true, melee: true);
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Cone; a.AreaRadius = 7f; a.ConeAngle = 90f;
            a.Displace = DisplaceMode.AwayFromSource; a.DisplaceDistance = 5f;
            a.Cooldown = 7f; a.Form = FormLock.Diverged;
        });
        var overcompute = Action(c, "Overcompute", a =>
        {
            // Five barbs at once, each locked on the target (ProjectileHoming Target: it, and only it).
            a.Id = "overcompute"; a.DisplayName = "Overcompute"; a.BehaviorId = "volley";
            a.Targeting = TargetType.Enemy; a.Range = 12f; a.IsRanged = true;
            a.Windup = 0.3f; a.Recovery = 0.6f; a.Cooldown = 7f;
            a.Impact = ImpactType.Light; a.Damage = 5f; a.BaseAccuracy = 1f; a.StunDuration = 0.2f; a.StrainOnTarget = 2f;   // per barb
            a.ProjectileSpeed = 7f; a.ProjectileAcceleration = 16f; a.ProjectileMaxSpeed = 26f; a.ProjectileRadius = 0.3f; a.ProjectileLifetime = 4f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("count", 5f), new BehaviorParam("every", 0f) };
            a.ProjectileHoming = ProjectileHoming.Target;
            a.DivergedVersion = repress;
        });
        // Measurement / Unleash.
        var unleash = Action(c, "Unleash", a =>
        {
            Attack(a, "unleash", "Unleash", "area_attack", range: 0f, windup: 0.5f, recovery: 0.2f, damage: 0f, accuracy: 1f, stun: 0.8f, strain: 30f, melee: true);
            a.Targeting = TargetType.Self; a.Shape = AreaShape.Circle; a.AreaRadius = 9f;
            a.StrainOnSelf = -30f; a.Cooldown = 9f; a.Form = FormLock.Diverged;
        });
        var measurement = Action(c, "Measurement", a =>
        {
            a.Id = "measurement"; a.DisplayName = "Measurement"; a.BehaviorId = "status_spell";
            a.Targeting = TargetType.Enemy; a.Range = 16f; a.IsRanged = true;
            a.Windup = 0.5f; a.Recovery = 0.2f; a.Cooldown = 9f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Marked, Duration = 2f, AppliesTo = StatusTarget.Enemies }.Add(StatId.IncomingAccuracy, 0.25f).Add(StatId.Dodge, -0.25f),
                new StatusSpec { Id = StatusIds.Measured, Duration = 2f, AppliesTo = StatusTarget.Enemies, Look = new StatusLook { Name = "Measured", Word = "SLOWED", Color = new Color(0.55f, 0.6f, 0.9f) } }.Mult(StatId.MoveSpeed, 0.25f),
            };
            a.DivergedVersion = unleash;
        });
        // Fray The Mind / Rampage.
        var rampage = Action(c, "Rampage", a =>
        {
            Attack(a, "rampage", "Rampage", "rampage", range: 6f, windup: 0.2f, recovery: 0.2f, damage: 23f, accuracy: 1f, stun: 0.6f, strain: 8f, heavy: true, melee: true);
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 5f;
            a.Cooldown = 1f; a.Form = FormLock.Diverged;
        });
        var fray = Action(c, "FrayTheMind", a =>
        {
            Attack(a, "fray_the_mind", "Fray The Mind", "fray", range: 10f, windup: 0.3f, recovery: 0.3f, damage: 15f, accuracy: 1f, stun: 0.7f, strain: 6f);
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 1.1f;   // aimed as a direction, its path shown
            a.ProjectileSpeed = 7f; a.ProjectileAcceleration = 0f; a.ProjectileMaxSpeed = 7f; a.ProjectileRadius = 0.55f; a.ProjectileLifetime = 10f / 7f;   // 10m at 7 m/s
            a.Params = Straight(); a.ProjectileHoming = ProjectileHoming.None;
            a.DisplaceDistance = 5f;   // the user, knocked back the other way
            a.StrainOnSelf = 20f; a.Cooldown = 1f;
            a.DivergedVersion = rampage;
        });
        // ---- the second set: three more pairs, and abilities of one form only (ForsakenPsycheAbilities.cs)
        // Perplexity / Collapse.
        var collapse = Action(c, "Collapse", a =>
        {
            Attack(a, "collapse", "Collapse", "outburst", range: 10f, windup: 0.9f, recovery: 0.3f, damage: 0f, accuracy: 1f, stun: 2f, strain: 8f, heavy: true, melee: true);
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Circle; a.AreaRadius = 5f;
            a.Cooldown = 9f; a.Form = FormLock.Diverged;
        });
        var perplexity = Action(c, "Perplexity", a =>
        {
            Attack(a, "perplexity", "Perplexity", "projectile_shot", range: 12f, windup: 0.7f, recovery: 0.3f, damage: 10f, accuracy: 1f, stun: 2f, strain: 5f);
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 3f;   // aimed as a direction, its 1.5m-radius path shown
            a.ProjectileSpeed = 5f; a.ProjectileAcceleration = 0f; a.ProjectileMaxSpeed = 5f; a.ProjectileRadius = 1.5f; a.ProjectileLifetime = 12f / 5f;   // slow: 12m at 5 m/s
            a.Params = Straight(); a.ProjectileHoming = ProjectileHoming.None;
            a.Cooldown = 5f;
            a.DivergedVersion = collapse;
        });
        // Paranoia / Exort.
        var exort = Action(c, "Exort", a =>
        {
            a.Id = "exort"; a.DisplayName = "Exort"; a.BehaviorId = "aura";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.Range = 0f;
            a.Windup = 0.5f; a.Recovery = 0.1f; a.Cooldown = 7f; a.Damage = 0f; a.StunDuration = 0f;
            a.Shape = AreaShape.Circle; a.AreaRadius = 5f; a.AuraSeconds = 3f; a.AuraStrainPerSecond = 10f;   // enemies inside gain strain
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = "exort", Duration = 3f, StrainPerSecond = -10f, Look = new StatusLook { Name = "Exort", Word = "EXORT", Color = new Color(0.55f, 0.3f, 0.7f) } } };
            a.Form = FormLock.Diverged;
        });
        var paranoia = Action(c, "Paranoia", a =>
        {
            a.Id = "paranoia"; a.DisplayName = "Paranoia"; a.BehaviorId = "strain_siphon";
            a.Targeting = TargetType.Enemy; a.IsRanged = true; a.Range = 11f;
            a.Windup = 0.5f; a.Recovery = 0f; a.Cooldown = 6f; a.Damage = 0f; a.StunDuration = 0f;
            a.ChannelSeconds = 1.5f; a.ChannelNeedsSight = true;
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Crippled, Duration = 1.5f, AppliesTo = StatusTarget.Enemies }.Mult(StatId.MoveSpeed, 0.5f).Mult(StatId.DashDistance, 0.5f).With(StatusFlags.NoDash),
                new StatusSpec { Id = "paranoia", Duration = 1.5f, AppliesTo = StatusTarget.Enemies, StrainPerSecond = 20f, Look = new StatusLook { Name = "Paranoia", Word = "PARANOIA", Color = new Color(0.6f, 0.35f, 0.75f) } },
            };
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = "paranoia_relief", Duration = 1.5f, StrainPerSecond = -20f, Look = new StatusLook { Name = "Paranoia" } } };
            a.DivergedVersion = exort;
        });
        // Controlled Burst / Howling End.
        var howling = Action(c, "HowlingEnd", a =>
        {
            Attack(a, "howling_end", "Howling End", "howling_end", range: 5f, windup: 0f, recovery: 0.75f, damage: 12f, accuracy: 1f, stun: 0.75f, strain: 6f, heavy: true, melee: true);
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 4f;
            a.IsCharge = true; a.MaxChargeSeconds = 2f;
            a.DisplaceDistance = 4f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("max_scale", 3f) };
            a.Cooldown = 7f; a.Form = FormLock.Diverged;
        });
        var burst = Action(c, "ControlledBurst", a =>
        {
            Attack(a, "controlled_burst", "Controlled Burst", "burst_volley", range: 10f, windup: 0.5f, recovery: 0.3f, damage: 5f, accuracy: 1f, stun: 0.1f, strain: 2f);
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 1f;   // aimed as a direction
            a.ProjectileSpeed = 12f; a.ProjectileAcceleration = 0f; a.ProjectileMaxSpeed = 12f; a.ProjectileRadius = 0.3f; a.ProjectileLifetime = 10f / 12f;
            a.ProjectileHoming = ProjectileHoming.ClosestEnemy; a.ProjectileHomingDelay = 0.1f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("count", 5f), new BehaviorParam("spread", 60f) };
            a.StrainOnSelf = 15f; a.Cooldown = 3f;
            a.DivergedVersion = howling;
        });
        // Diverged only.
        var blind = Action(c, "BlindRampage", a =>
        {
            Attack(a, "blind_rampage", "Blind Rampage", "blind_rampage", range: 5f, windup: 0.3f, recovery: 0.5f, damage: 13f, accuracy: 1f, stun: 0.3f, strain: 6f, heavy: true, melee: true);
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.LineWidth = 4f;
            a.Form = FormLock.Diverged;
        });
        var berserk = Action(c, "Berserk", a =>
        {
            a.Id = "berserk"; a.DisplayName = "Berserk"; a.BehaviorId = "berserk";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.Range = 0f;
            a.Windup = 0.7f; a.Recovery = 0f; a.Cooldown = 8f; a.Damage = 0f; a.StunDuration = 0f;
            a.AreaRadius = 9f; a.LinkedAction = blind;
            a.Params = new List<BehaviorParam> { new BehaviorParam("casts", 5f) };
            a.SelfStatusesDuringWindup = new List<StatusSpec> { UnstoppableWindup() };
            a.Form = FormLock.Diverged;
        });
        var withdrawal = Action(c, "Withdrawal", a =>
        {
            a.Id = "withdrawal"; a.DisplayName = "Withdrawal"; a.BehaviorId = "withdrawal";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.Range = 0f;
            a.Windup = 0.4f; a.Recovery = 0f; a.Cooldown = 7f; a.Damage = 0f; a.StunDuration = 0f;
            a.ChannelSeconds = 3f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("weakpoints", 4f) };
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = "withdrawal", Duration = 3f, StrainPerSecond = -50f, Look = new StatusLook { Name = "Withdrawal", Word = "WITHDRAWN", Color = new Color(0.45f, 0.45f, 0.6f) } } };   // -5 every 0.1s
            a.Form = FormLock.Diverged;
        });
        var madnessSpills = Action(c, "MadnessSpillsForth", a =>
        {
            a.Id = "madness_spills_forth"; a.DisplayName = "Madness Spills Forth"; a.BehaviorId = "madness_spills";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.Range = 15f;
            a.Windup = 0.9f; a.Recovery = 0f; a.Cooldown = 8f; a.Damage = 0f; a.StunDuration = 0f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("hysteria", 5f), new BehaviorParam("strikes", 3f) };
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Frenzied, Duration = 10f, Look = new StatusLook { Name = "Frenzied", Word = "FRENZIED", Color = new Color(0.8f, 0.25f, 0.3f) } }.Mult(StatId.ActionSpeed, 2f) };   // +100%, until the strikes are done
            a.Form = FormLock.Diverged;
        });
        var feast = Action(c, "Feast", a =>
        {
            Attack(a, "feast", "Feast", "feast", range: 2f, windup: 0.4f, recovery: 0.4f, damage: 15f, accuracy: 1f, stun: 0f, strain: 8f, heavy: true, melee: true);
            a.Params = new List<BehaviorParam> { new BehaviorParam("missing_share", 0.25f), new BehaviorParam("heal_on_kill", 35f), new BehaviorParam("hysteria_on_kill", 5f) };
            a.Cooldown = 9f; a.Form = FormLock.Diverged;
        });
        var shatter = Action(c, "ShatterTheFoundations", a =>
        {
            Attack(a, "shatter_the_foundations", "Shatter The Foundations", "shatter_foundations", range: 2.5f, windup: 0.6f, recovery: 0.3f, damage: 30f, accuracy: 1f, stun: 0.6f, strain: 10f, heavy: true, melee: true);
            a.StrainOnSelf = 50f; a.CanTranscend = true; a.TranscendStrain = 15f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("hysteria", 3f), new BehaviorParam("transcend_damage", 30f), new BehaviorParam("transcend_hysteria", 6f) };
            a.Cooldown = 4f; a.Form = FormLock.Diverged;
        });
        // Composed only.
        var cacophony = Action(c, "MiserableCacophony", a =>
        {
            a.Id = "miserable_cacophony"; a.DisplayName = "Miserable Cacophony"; a.BehaviorId = "cacophony";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.Range = 0f;
            a.Windup = 0.1f; a.Recovery = 0.1f; a.Cooldown = 6f; a.Damage = 0f; a.StunDuration = 0f;
            a.Heal = 30f; a.StrainOnSelf = 15f; a.AreaRadius = 6f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("ally_strain", 15f) };
            a.Form = FormLock.Composed;
        });
        System.Action<ActionDefinition, string, string, float> porcupineInit = (a, id, name, channel) =>
        {
            Attack(a, id, name, "channel_barrage", range: 10f, windup: 0.2f, recovery: 0f, damage: 5f, accuracy: 1f, stun: 0.1f, strain: 2f);
            a.Targeting = TargetType.Self; a.Range = 0f;
            a.ChannelSeconds = channel;
            a.ProjectileSpeed = 12f; a.ProjectileAcceleration = 0f; a.ProjectileMaxSpeed = 12f; a.ProjectileRadius = 0.3f; a.ProjectileLifetime = 10f / 12f;
            a.ProjectileHoming = ProjectileHoming.ClosestEnemy; a.ProjectileHomingDelay = 0.1f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("every", 0.2f), new BehaviorParam("aim", 0f) };
            a.Form = FormLock.Composed;
        };
        var porcupineAgain = Action(c, "PorcupineRecast", a =>
        {
            porcupineInit(a, "porcupine_recast", "Porcupine (recast)", 4f);
            a.RequiresLink = true; a.Cooldown = 0f;   // once, straight after Porcupine: twice as long
        });
        var porcupine = Action(c, "Porcupine", a =>
        {
            porcupineInit(a, "porcupine", "Porcupine", 2f);
            a.Cooldown = 10f; a.LinkedAbilities = new List<ActionDefinition> { porcupineAgain };
        });
        var visions = Action(c, "WretchedVisions", a =>
        {
            a.Id = "wretched_visions"; a.DisplayName = "Wretched Visions"; a.BehaviorId = "wretched_visions";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.Range = 0f;
            a.Windup = 0f; a.Recovery = 0f; a.Cooldown = 13f;
            a.Impact = ImpactType.Light; a.Damage = 0f; a.BaseAccuracy = 1f; a.StunDuration = 0.75f;
            a.Shape = AreaShape.Circle; a.AreaRadius = 20f;
            a.IsCharge = true; a.MaxChargeSeconds = 3f; a.ChargeStrainPerSecond = 50f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("hysteria_per_second", 3f) };
            a.Form = FormLock.Composed;
        });
        var simplicity = Action(c, "Simplicity", a =>
        {
            a.Id = "simplicity"; a.DisplayName = "Simplicity"; a.BehaviorId = "self_buff";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.Range = 0f;
            a.Windup = 0.3f; a.Recovery = 0f; a.Cooldown = 10f; a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatuses = new List<StatusSpec>
            {
                new StatusSpec { Id = "simplicity", Duration = 3f, StrainPerSecond = -20f, Look = new StatusLook { Name = "Simplicity", Word = "HASTE", Color = new Color(0.6f, 0.85f, 0.95f) } }
                    .Mult(StatId.ActionSpeed, 1.5f).With(StatusFlags.BasicAttackOnly),
            };
            a.Form = FormLock.Composed;
        });
        var agitation = Action(c, "Agitation", a =>
        {
            Attack(a, "agitation", "Agitation", "channel_barrage", range: 9f, windup: 0.7f, recovery: 0.5f, damage: 6f, accuracy: 1f, stun: 0.5f, strain: 3f);
            a.ChannelSeconds = 2.5f;
            a.ProjectileSpeed = 15f; a.ProjectileAcceleration = 0f; a.ProjectileMaxSpeed = 15f; a.ProjectileRadius = 0.3f; a.ProjectileLifetime = 11f / 15f;   // 11m
            a.ProjectileHoming = ProjectileHoming.None;
            a.Params = new List<BehaviorParam> { new BehaviorParam("launch_spread", 0f), new BehaviorParam("launch_min_pitch", -89f), new BehaviorParam("every", 0.2f), new BehaviorParam("aim", 1f) };
            a.Cooldown = 13f; a.Form = FormLock.Composed;
        });
        var psyche = new[] { perplexity, paranoia, burst, berserk, withdrawal, madnessSpills, feast, shatter, cacophony, porcupine, visions, simplicity, agitation };

        // NEUROSIS and REGRESSION: cast for it by Entropy Beast, never ordered.
        var unstoppable = new StatusSpec { Id = StatusIds.Unstoppable, Duration = 1.5f }.With(StatusFlags.Unstoppable);
        var neurosis = Action(c, "Neurosis", a =>
        {
            a.Id = "neurosis"; a.DisplayName = "NEUROSIS"; a.BehaviorId = "forsaken_form";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.Range = 0f;
            a.Windup = 1.5f; a.Recovery = 0f; a.Cooldown = 0f; a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatusesDuringWindup = new List<StatusSpec> { unstoppable };
            a.SelfStatuses = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Diverged, Duration = 100000f, Look = new StatusLook { Name = "Diverged", Word = "DIVERGED", Color = new Color(0.55f, 0.2f, 0.65f), Important = true } }
                    .Add(StatId.MoveSpeed, 5f).Add(StatId.Block, 0.3f),
            };
            a.Params = new List<BehaviorParam>
            {
                new BehaviorParam("diverge", 1f), new BehaviorParam("drain", 15f), new BehaviorParam("frenzied_drain", 30f),
                new BehaviorParam("hysteria_every", 1f), new BehaviorParam("hysteria_limit", 20f), new BehaviorParam("hysteria_damage", 1f),
            };
        });
        var regression = Action(c, "Regression", a =>
        {
            a.Id = "regression"; a.DisplayName = "REGRESSION"; a.BehaviorId = "forsaken_form";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.Range = 0f;
            a.Windup = 1.5f; a.Recovery = 0f; a.Cooldown = 0f; a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatusesDuringWindup = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Unstoppable, Duration = 1.5f }.With(StatusFlags.Unstoppable) };
            a.Params = new List<BehaviorParam> { new BehaviorParam("diverge", 0f) };
        });
        var shattered = Action(c, "ShatteredMind", a =>
        {
            a.Id = "shattered_mind"; a.DisplayName = "SHATTERED MIND"; a.BehaviorId = "shattered_mind";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.Range = 0f;
            a.Windup = 0.75f; a.Recovery = 0f; a.Cooldown = 0f; a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatusesDuringWindup = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Unstoppable, Duration = 0.75f }.With(StatusFlags.Unstoppable) };
        });
        var forsaken = Unit(c, u =>
        {
            u.DisplayName = "Forsaken"; u.MaxHealth = 120f; u.MaxStrain = 100f; u.BaseDodge = 0f; u.MoveSpeed = 5f; u.DashDistance = 3f;
            u.MaxEnergy = 0f; u.StartingEnergy = 0f;
            u.StrainName = "";
            u.BasicAttack = divulge;
            u.Actions = new List<ActionDefinition> { overcompute, measurement, fray };
            u.Passives = new List<string> { ForsakenRules.EntropyBeast };
            u.DivergeAction = neurosis; u.RegressAction = regression; u.InsanityAction = shattered;
            u.ExcludedEtchings = new List<string> { "suffer_beyond_your_limits", "untethered_to_sanity", "desecrate_your_being" };
            u.Description = ForsakenDescription;
            u.ViewPrefab = viewPrefab;
        }, new Dictionary<int, System.Action<UnitDefinition>>
        {
            { 16, u => { u.StrainName = ""; u.Description = ForsakenDescription; } },   // Entropy is Strain again
        });
        Grant(forsaken, null, psyche);   // an asset made before them gets them too (learnable: not in the starting set)
        return forsaken;
    }

    private const string ForsakenDescription = "A mind split in two. Composed, it harries from range; at maximum Strain it is torn into its Diverged form, a fast, heavily guarded beast that rips through enemies until its Strain runs dry.";

    // ------------------------------------------------------------------ Enemy types (each with its own AI profile, see UnitAIs)
    // Their abilities are their own assets, even where they copy a squad ability, so each can be tuned on its own.

    public static Enemies CreateEnemies(GameObject viewPrefab)
    {
        var wraith = CreateWraith(viewPrefab);   // first: the Monarch summons it
        // Deliverance's four parts first: Split The Minds brings them.
        var syne = CreateDeliverancePart(viewPrefab, "Syne", SyneAI.Style, DeliveranceParts.PathToVictory, health: 75f, strain: 75f, moveSpeed: 9f);
        var alio = CreateDeliverancePart(viewPrefab, "Alio", AlioAI.Style, DeliveranceParts.PlightUponStructure, health: 100f, strain: 125f, moveSpeed: 6f);
        var revl = CreateDeliverancePart(viewPrefab, "Revl", RevlAI.Style, DeliveranceParts.SingleMindedPerfection, health: 125f, strain: 75f, moveSpeed: 12f, dodge: 0.25f, extra: Equipose());
        var wex = CreateDeliverancePart(viewPrefab, "Wex", WexAI.Style, DeliveranceParts.LastAttachments, health: 145f, strain: 125f, moveSpeed: 7.5f, block: 0.2f);
        return new Enemies
        {
            Sniper = CreateSniper(viewPrefab), Assassin = CreateAssassin(viewPrefab), Skirmisher = CreateSkirmisher(viewPrefab), Healer = CreateHealer(viewPrefab),
            Caster = CreateCaster(viewPrefab), Brutebeast = CreateBrutebeast(viewPrefab),
            Wraith = wraith, Monarch = CreateMonarch(viewPrefab, wraith), Zola = CreateZola(viewPrefab), Primavaeran = CreatePrimavaeran(viewPrefab), Exemplar = CreateExemplar(viewPrefab),
            Deliverance = CreateDeliverance(viewPrefab, syne, alio, revl, wex), Syne = syne, Alio = alio, Revl = revl, Wex = wex,
            Howler = CreateHowler(viewPrefab), Matriarch = CreateMatriarch(viewPrefab), Omen = CreateOmen(viewPrefab),
            FifthNotion = CreateFifthNotion(), Obliterator = CreateObliterator(viewPrefab), Convergence = CreateConvergence(viewPrefab, wraith),
        };
    }

    // ------------------------------------------------------------------ map objectives (the mission builder stands them on MapTemplate.ObjectiveSpawns)

    /// <summary>
    /// The Omen: a map objective. It stands where the map puts it and can't walk, Block, Dash or dodge (ObjectiveAI); it
    /// casts CONVERGE REALITIES again and again, each bringing Temperance 5s sooner, UNSTOPPABLE through the 10s windup (an
    /// Unravel still breaks it: 50 strain). It doesn't count toward victory.
    /// </summary>
    public static UnitDefinition CreateOmen(GameObject viewPrefab)
    {
        const string c = "Omen";
        var converge = Action(c, "ConvergeRealities", a =>
        {
            a.Id = "converge_realities"; a.DisplayName = "Converge Realities"; a.BehaviorId = "converge_realities";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 10f; a.Recovery = 0f; a.Cooldown = 0f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatusesDuringWindup = new List<StatusSpec> { UnstoppableWindup() };
            a.Params = new List<BehaviorParam> { new BehaviorParam("hasten_seconds", 5f) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Omen"; u.MaxHealth = 75f; u.MaxStrain = 50f; u.BaseDodge = 0f; u.MoveSpeed = 0f; u.AIProfile = ObjectiveAI.Style;
            u.CannotMove = true; u.CannotBlock = true; u.CannotDash = true; u.CannotDodge = true; u.CannotFocus = true; u.MapObjective = true;
            u.Actions = new List<ActionDefinition> { converge };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>
    /// Fifth Notion: a map objective with no body (UnitDefinition.Bodiless). The mission builder picks it only with an enemy of
    /// 5+ points in the mission (CarrierMinCost), for 2 + half that enemy's points; its condition (MissionRules "fifth_notion",
    /// given by MissionBuilderAssets) casts BROKEN ASCENSION for one of them 3s in.
    /// </summary>
    public static UnitDefinition CreateFifthNotion()
    {
        const string c = "FifthNotion";
        var ascension = Action(c, "BrokenAscension", a =>
        {
            a.Id = "broken_ascension"; a.DisplayName = "BROKEN ASCENSION"; a.BehaviorId = "broken_ascension";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 3f; a.Recovery = 0f; a.Cooldown = 0f; a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatusesDuringWindup = new List<StatusSpec> { UnstoppableWindup() };
            var boon = new StatusSpec
            {
                Id = BrokenAscensionBehavior.StatusId, Duration = 100000f,
                Look = new StatusLook { Name = "Broken Ascension", Word = "ASCENDED", Color = new Color(1f, 0.9f, 0.55f), Important = true },
            }.Mult(StatId.ActionSpeed, 1.5f);   // a status's action speed speeds its walking too
            boon.ActionModifiers.Add(new ActionModifier("", ActionStat.Cooldown, ModOp.Multiply, 0.5f));
            a.SelfStatuses = new List<StatusSpec> { boon };
            a.Params = new List<BehaviorParam> { new BehaviorParam("max_health", 150f), new BehaviorParam("max_strain", 100f) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Fifth Notion"; u.MaxHealth = 1f; u.MaxStrain = 1f; u.MoveSpeed = 0f;
            u.MapObjective = true; u.Bodiless = true; u.CarrierMinCost = 5; u.CarrierCostShare = 0.5f;
            u.CannotMove = true; u.CannotBlock = true; u.CannotDash = true; u.CannotDodge = true; u.CannotFocus = true;
            u.Description = "Three seconds in, a beam of light strikes one of the strongest enemies, which casts BROKEN ASCENSION: far faster and tougher for the rest of the battle. Whoever kills it is struck in turn, and TEMPERANCE comes sooner.";
            u.Actions = new List<ActionDefinition> { ascension };
        });
    }

    /// <summary>
    /// The Obliterator: a map objective, a Makina that stands still (the Omen's rules: no walking, Block, Dash, dodge or Focus)
    /// and never sheds strain. It casts PURGE MINDS again and again. The squad's units within 5m of it have Overwrite; at
    /// max strain it goes over to the squad (MaxStrainRule.ChangeSides), until an Unravel sends it back.
    /// </summary>
    public static UnitDefinition CreateObliterator(GameObject viewPrefab)
    {
        const string c = "Obliterator";
        var purge = Action(c, "PurgeMinds", a =>
        {
            a.Id = "purge_minds"; a.DisplayName = "PURGE MINDS"; a.BehaviorId = "purge_minds";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 2f; a.Recovery = 0f; a.Cooldown = 5f; a.Damage = 0f; a.StunDuration = 0f;
            a.Impact = ImpactType.Heavy; a.WindupDisplay = WindupDisplay.Heavy;
            a.Params = new List<BehaviorParam> { new BehaviorParam("min_stun", 0.5f), new BehaviorParam("max_stun", 2f), new BehaviorParam("near", 5f), new BehaviorParam("far", 20f) };
        });
        var overwrite = Action(c, "Overwrite", a =>
        {
            a.Id = "overwrite"; a.DisplayName = "Overwrite"; a.BehaviorId = "overwrite";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 0f; a.Recovery = 0f; a.Cooldown = 0f; a.Damage = 0f; a.StunDuration = 0f;
            a.ChannelSeconds = 60f;   // at most: it ends as the Obliterator goes over
            a.Params = new List<BehaviorParam> { new BehaviorParam("strain_per_second", 20f) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Obliterator"; u.MaxHealth = 300f; u.MaxStrain = 100f; u.BaseDodge = 0f; u.MoveSpeed = 0f; u.AIProfile = ObjectiveAI.Style;
            u.Makina = true; u.StrainPerSecond = 0f; u.StrainRecoveryPerSecond = 0f; u.AtMaxStrain = MaxStrainRule.ChangeSides;
            u.ProximityAction = overwrite; u.ProximityRadius = 5f;
            u.CannotMove = true; u.CannotBlock = true; u.CannotDash = true; u.CannotDodge = true; u.CannotFocus = true; u.MapObjective = true;
            u.Description = "A Makina that stuns the squad again and again, longer the closer they stand. Near it, a unit can Overwrite it: at maximum strain it fights for the squad, until an enemy Unravels it.";
            u.Actions = new List<ActionDefinition> { purge };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>
    /// Convergence: a neutral map objective (NeutralObjective: Team.Rogue), a Makina that walks (MakinaWalks) but can't Dash,
    /// Block or Focus, wandering within 30m of the map's centre (WanderAI). Its Mnemonic Storm (25m) cuts sight in and out and
    /// raises the fallen in it as Wraiths. A killing blow makes it cast ANAMNESIS instead (LastStandAction).
    /// </summary>
    public static UnitDefinition CreateConvergence(GameObject viewPrefab, UnitDefinition wraith)
    {
        const string c = "Convergence";
        var anamnesis = Action(c, "Anamnesis", a =>
        {
            a.Id = "anamnesis"; a.DisplayName = "ANAMNESIS"; a.BehaviorId = "anamnesis";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 0.5f; a.Recovery = 0f; a.Cooldown = 0f; a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatusesDuringWindup = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Unkillable, Duration = 0f }.With(StatusFlags.Unkillable) };
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Shielded, Duration = 10f, Shield = 50f } };
            a.ChannelSeconds = 10f;
            a.SummonUnit = wraith;
            a.Params = new List<BehaviorParam> { new BehaviorParam("spawn_every", 0.5f) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Convergence"; u.MaxHealth = 300f; u.MaxStrain = 100f; u.BaseDodge = 0f; u.MoveSpeed = 3f; u.AIProfile = WanderAI.Style;
            u.Makina = true; u.MakinaWalks = true; u.StrainPerSecond = 0f; u.StrainRecoveryPerSecond = 0f; u.AtMaxStrain = MaxStrainRule.Nothing;
            u.CannotBlock = true; u.CannotDash = true; u.CannotFocus = true; u.MapObjective = true; u.NeutralObjective = true;
            u.StormRadius = 25f; u.ReviveAs = wraith; u.ReviveShare = 0.5f; u.WanderRadius = 30f;
            u.LastStandAction = anamnesis;
            u.StartingStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Hidden, Duration = 10f }.With(StatusFlags.Untargetable | StatusFlags.BreaksOnDamage) };
            u.Description = "A neutral Makina wandering the middle of the map inside the Mnemonic Storm: sight can't pass in or out, and anyone who falls inside rises as an enemy Wraith. Unravelling it blows the storm away for a while. Struck down, it casts ANAMNESIS and pours out Wraiths before it dies.";
            u.Actions = new List<ActionDefinition>();
            u.ViewPrefab = viewPrefab;
        });
    }

    // ------------------------------------------------------------------ Howler, Matriarch

    /// <summary>Howling Lament's slow on everyone it reaches.</summary>
    public const string HowlSlowed = "howl_slowed";

    /// <summary>
    /// The Howler: a quadruped pack hunter (PackAI: packs with a leader, Prowl / Retaliate / Attack). It can't Block or
    /// Focus. Ravenous Jaws is its basic attack; Howling Lament its leader's call (only the leader uses it: the AI's rule).
    /// Asked for as 0.9 range, the bite reaches MeleeStrikeRange: ranges run centre to centre, and two bodies standing
    /// together are already more than 0.9m apart.
    /// </summary>
    public static UnitDefinition CreateHowler(GameObject viewPrefab)
    {
        const string c = "Howler";
        var jaws = Action(c, "RavenousJaws", a =>
        {
            Attack(a, "ravenous_jaws", "Ravenous Jaws", "basic_attack", range: MeleeStrikeRange, windup: 0.4f, recovery: 0.6f, damage: 11f, accuracy: 1f, stun: 0.3f, strain: 6f, heavy: true, melee: true);
            a.Cooldown = 0f;
        });
        var lament = Action(c, "HowlingLament", a =>
        {
            // Everyone within 30m: 50% slower walking for 2s. The target: FATED (actions 50% slower) for 2s, and the pack sets on it.
            a.Id = "howling_lament"; a.DisplayName = "Howling Lament"; a.BehaviorId = "howl";
            a.Targeting = TargetType.Enemy; a.Range = 30f; a.IsRanged = true; a.PiercesTerrain = true;
            a.Shape = AreaShape.Circle; a.AreaRadius = 30f;
            a.Windup = 0.75f; a.Recovery = 0f; a.Cooldown = 9f; a.StartsOnCooldown = true;
            a.Impact = ImpactType.Light; a.Damage = 0f; a.StunDuration = 0f;
            a.AuraStatuses = new List<StatusSpec>
            {
                new StatusSpec { Id = HowlSlowed, Duration = 2f, AppliesTo = StatusTarget.Enemies, Look = new StatusLook { Name = "Howled", Word = "SLOWED", Color = new Color(0.55f, 0.6f, 0.85f) } }.Mult(StatId.MoveSpeed, 0.5f),
            };
            a.TargetStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Fated, Duration = 2f, AppliesTo = StatusTarget.Enemies }.Mult(StatId.ActionSpeed, 0.5f),
            };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Howler"; u.MaxHealth = 40f; u.MaxStrain = 40f; u.BaseDodge = 0.1f; u.MoveSpeed = 5f; u.AIProfile = HowlerAI.Style;
            u.CannotBlock = true; u.CannotFocus = true;
            u.BodyHeight = 1.1f; u.EyeHeight = 0.85f; u.BodyRadius = 0.45f;
            u.BasicAttack = jaws;
            u.Actions = new List<ActionDefinition> { lament };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>
    /// The Matriarch: a floating jellyfish that keeps its distance (MatriarchAI). Needlestorm (volley) sends out homing
    /// barbs, projectiles (BattleSimulation.Projectiles.cs); Carapace (volley_stream) shields it and keeps barbs coming,
    /// Needlestorm's (its LinkedAction); Captivate (reel) stuns a target and drags it in for a heavy blow. Captivate starts
    /// the battle on cooldown.
    /// </summary>
    public static UnitDefinition CreateMatriarch(GameObject viewPrefab)
    {
        const string c = "Matriarch";
        var needles = Action(c, "Needlestorm", a =>
        {
            a.Id = "needlestorm"; a.DisplayName = "Needlestorm"; a.BehaviorId = "volley";
            a.Targeting = TargetType.Self; a.IsRanged = true; a.Range = 0f;
            a.Windup = 0.6f; a.Recovery = 0.5f; a.Cooldown = 2.5f;
            a.Impact = ImpactType.Light; a.Damage = 6f; a.BaseAccuracy = 1f; a.StunDuration = 0.1f; a.StrainOnTarget = 3f;   // per barb
            a.ProjectileSpeed = 7f; a.ProjectileAcceleration = 16f; a.ProjectileMaxSpeed = 26f; a.ProjectileRadius = 0.3f;
            a.ProjectileLifetime = 4f;   // a barb that hasn't found anyone in 4s falls apart
            a.Params = new List<BehaviorParam> { new BehaviorParam("count", 10f), new BehaviorParam("every", 0.1f) };
        });
        var carapace = Action(c, "Carapace", a =>
        {
            a.Id = "carapace"; a.DisplayName = "Carapace"; a.BehaviorId = "volley_stream";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 0.1f; a.Recovery = 0f; a.Cooldown = 8f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.SelfStatuses = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Shielded, Duration = 3f, Shield = 35f },
                new StatusSpec { Id = "carapace", Duration = 3f, Look = new StatusLook { Name = "Carapace", Word = "CARAPACE", Color = new Color(0.55f, 0.95f, 0.9f) } }.Mult(StatId.MoveSpeed, 1.5f),
            };
            a.LinkedAction = needles;   // its barbs are Needlestorm's
            a.Params = new List<BehaviorParam> { new BehaviorParam("every", 0.4f), new BehaviorParam("seconds", 3f) };
        });
        var captivate = Action(c, "Captivate", a =>
        {
            a.Id = "captivate"; a.DisplayName = "Captivate"; a.BehaviorId = "reel";
            a.Targeting = TargetType.Enemy; a.Range = 17f; a.IsRanged = true;
            a.Windup = 1.5f; a.Recovery = 0.75f; a.Cooldown = 10f; a.StartsOnCooldown = true;
            a.ChannelSeconds = 3f;
            a.Impact = ImpactType.Heavy; a.Damage = 50f; a.BaseAccuracy = 1f; a.StunDuration = 1.5f; a.StrainOnTarget = 20f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("pull_speed", 6f) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Matriarch"; u.MaxHealth = 75f; u.MaxStrain = 90f; u.BaseDodge = 0.15f; u.MoveSpeed = 5f; u.AIProfile = MatriarchAI.Style;
            u.BodyHeight = 2.8f; u.EyeHeight = 2.3f; u.BodyRadius = 0.7f;
            u.Actions = new List<ActionDefinition> { captivate, carapace, needles };
            u.ViewPrefab = viewPrefab;
        });
    }

    // ------------------------------------------------------------------ Deliverance, the final boss, and its parts

    /// <summary>
    /// Deliverance, melded into one (phase one): a boss on a side of its own (the encounter puts it on Team Rogue), fighting
    /// the squad and the enemy's reinforcements alike. Unravel stuns it half as long; Freedom's Embrace runs the clock on the
    /// player's orders; the blow that would kill it splits it into its four parts (Split The Minds).
    /// </summary>
    private static UnitDefinition CreateDeliverance(GameObject viewPrefab, UnitDefinition syne, UnitDefinition alio, UnitDefinition revl, UnitDefinition wex)
    {
        const string c = "Deliverance";
        var disassociate = Action(c, "Disassociate", a =>
        {
            Attack(a, "disassociate", "Disassociate", "basic_attack", range: 3f, windup: 0.2f, recovery: 0.2f, damage: 14f, accuracy: 1f, stun: 0f, strain: 15f, melee: true);
            a.Cooldown = 1f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Perplexity, Duration = 2f } };   // opens Slip on them
        });
        var hatred = Action(c, "PraasHatred", a =>
        {
            // A chain attack with no end: past 2 follow-ups on the same target, heavy and double damage (PraasHatredBehavior).
            Attack(a, "praas_hatred", "Praa's Hatred", "praas_hatred", range: 2f, windup: 0.1f, recovery: 0.1f, damage: 10f, accuracy: 1f, stun: 0.4f, strain: 5f, melee: true);
            a.StrainOnSelf = 5f; a.Cooldown = 0f;
            a.ChainFollowups = 99; a.ChainWindow = 0.6f; a.ChainCostMultiplier = 1f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("heavy_after", 2f), new BehaviorParam("heavy_damage", 2f) };
        });
        var slip = Action(c, "Slip", a =>
        {
            // Through PERPLEXITY: behind a perplexed target at once, from anywhere (PerplexityStepBehavior).
            a.Id = "slip"; a.DisplayName = "Slip"; a.BehaviorId = "perplexity_step";
            a.Targeting = TargetType.Enemy; a.Range = 60f; a.IsRanged = false; a.PiercesTerrain = true;
            a.Windup = 0f; a.Recovery = 0f; a.Cooldown = 0f;
            a.Damage = 0f; a.StunDuration = 0f;
        });
        var dance = Action(c, "JoyousDance", a =>
        {
            // Dash away from enemies (keeping the target in range) during the windup, then a zap with one of three statuses.
            Attack(a, "joyous_dance", "Joyous Dance", "joyous_dance", range: 11f, windup: 0.2f, recovery: 0.1f, damage: 10f, accuracy: 1f, stun: 0f, strain: 5f);
            a.RequiredStatus = StatusIds.Festival;   // only during Festival Of Colors (not spent)
            a.Params = new List<BehaviorParam> { new BehaviorParam("dash_range", 5f) };
            a.RandomStatusesOnHit = new List<StatusSpec>
            {
                new StatusSpec { Id = StatusIds.Marked, Duration = 1.5f }.Add(StatId.IncomingAccuracy, 0.25f).Add(StatId.Dodge, -0.25f),
                new StatusSpec { Id = StatusIds.TimeSlowed, Duration = 1.5f }.Mult(StatId.ActionSpeed, 0.5f),
                new StatusSpec { Id = StatusIds.Immobilized, Duration = 1.5f }.With(StatusFlags.Rooted),
            };
        });
        var festival = Action(c, "FestivalOfColors", a =>
        {
            // +50% action speed (a status's action speed scales walking too: +50% move speed with it), and Joyous Dance.
            SelfBuff(a, "festival_of_colors", "Festival Of Colors", "self_buff", windup: 0.3f, recovery: 0f, cooldown: 9f,
                new StatusSpec { Id = StatusIds.Festival, Duration = 4f }.Mult(StatId.ActionSpeed, 1.5f));
            a.LinkedAction = dance;
        });
        var loop = Action(c, "CloseTheLoop", a =>
        {
            // Through walls; blocked or dodged, it teleports to them and FATES them (CloseTheLoopBehavior).
            Attack(a, "close_the_loop", "Close The Loop", "close_the_loop", range: 25f, windup: 0.5f, recovery: 0.1f, damage: 35f, accuracy: 1f, stun: 0.7f, strain: 17f, heavy: true);
            a.PiercesTerrain = true; a.Cooldown = 6f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("fated_seconds", 1.5f), new BehaviorParam("fated_speed", 0.35f) };
        });
        var stitch = Action(c, "Stitch", a =>
        {
            // The stun is the meld: 1s, the target lifted 5m over it while Deliverance heals inside it (StitchBehavior).
            Attack(a, "stitch", "Stitch", "stitch", range: 2f, windup: 0.3f, recovery: 0f, damage: 0f, accuracy: 1f, stun: 1f, strain: 0f, melee: true);
            a.Cooldown = 6f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("lift", 5f), new BehaviorParam("heal_per_second", 70f), new BehaviorParam("exit_dash", 5f) };
        });
        var glitch = Action(c, "Reduction", a =>
        {
            // A corrupted line: REDUCTION on everyone in it, half move speed and +1 strain every 0.1s for 6s.
            a.Id = "reduction_line"; a.DisplayName = "Q-<%~=}\\..?9RG*"; a.BehaviorId = "area_attack";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.Range = 11f; a.LineWidth = 5f; a.IsRanged = true;
            a.Windup = 0.4f; a.Recovery = 0.2f; a.Cooldown = 7f;
            a.Damage = 0f; a.BaseAccuracy = 1f; a.StunDuration = 0f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Reduction, Duration = 6f, StrainPerSecond = 10f }.Mult(StatId.MoveSpeed, 0.5f) };
        });
        var split = Action(c, "SplitTheMinds", a =>
        {
            // Never chosen: it starts by itself when the last blow lands (the split_the_minds passive).
            a.Id = "split_the_minds"; a.DisplayName = "SPLIT THE MINDS"; a.BehaviorId = "split_the_minds";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 2f; a.Recovery = 0f; a.Cooldown = 0f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.DisplaceDistance = 9f;   // the pulse's shove (Params: its damage)
            a.Params = new List<BehaviorParam> { new BehaviorParam("max_health_damage", 0.75f) };
            a.SummonUnits = new List<UnitDefinition> { syne, alio, revl, wex };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Deliverance"; u.MaxHealth = 210f; u.MaxStrain = 160f; u.BaseDodge = 0.2f; u.BaseBlock = 0.25f;
            u.MoveSpeed = 5.5f; u.DashDistance = 3.5f; u.BodyRadius = 0.45f; u.AIProfile = "deliverance"; u.Boss = true;
            u.Passives = new List<string> { DeliverancePassives.UnravelResistance, DeliverancePassives.FreedomsEmbrace, DeliverancePassives.SplitTheMinds, DeliverancePassives.HuntsTheSquad };
            u.BasicAttack = disassociate;
            u.Actions = new List<ActionDefinition> { hatred, slip, festival, dance, loop, stitch, glitch, split };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>
    /// Deliverance's four parts (phase two). Each starts with one ability, Imprint Upon Itself (copy a random ability from a
    /// squad unit's loadout: the one asset all four share, each slowing its own copy as it uses it), and a passive of its own
    /// (DeliveranceParts). Revl also holds EQUIPOSE, which it never chooses: its passive casts it at max strain.
    /// </summary>
    private static ActionDefinition ImprintUponItself()
    {
        return Action("Deliverance", "ImprintUponItself", a =>
        {
            a.Id = "imprint_upon_itself"; a.DisplayName = "Imprint Upon Itself"; a.BehaviorId = "imprint";
            a.Targeting = TargetType.Enemy; a.Range = 25f; a.IsRanged = true; a.PiercesTerrain = true;
            a.Windup = 0.1f; a.Recovery = 0.1f; a.Cooldown = 0.25f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("windup_step", 0.1f), new BehaviorParam("recovery_step", 0.1f), new BehaviorParam("range_step", 2f), new BehaviorParam("cooldown_step", 0.25f) };
        });
    }

    private static UnitDefinition CreateDeliverancePart(GameObject viewPrefab, string name, string style, string passive, float health, float strain, float moveSpeed,
                                                        float dodge = 0.15f, float block = 0f, ActionDefinition extra = null)
    {
        var imprint = ImprintUponItself();
        return Unit(name, u =>
        {
            u.DisplayName = name; u.MaxHealth = health; u.MaxStrain = strain; u.MoveSpeed = moveSpeed; u.BaseDodge = dodge; u.BaseBlock = block;
            u.AIProfile = style; u.Boss = true;
            u.Passives = new List<string> { DeliverancePassives.UnboundTime, passive };
            u.BasicAttack = null;
            u.Actions = extra != null ? new List<ActionDefinition> { imprint, extra } : new List<ActionDefinition> { imprint };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>Revl's EQUIPOSE: Unstoppable over a 2s windup that drains its strain, then a 12m wave: 25 damage, 75% slower walking.</summary>
    private static ActionDefinition Equipose()
    {
        return Action("Revl", "Equipose", a =>
        {
            a.Id = "equipose"; a.DisplayName = "EQUIPOSE"; a.BehaviorId = "equipose";
            a.Targeting = TargetType.Self; a.Shape = AreaShape.Circle; a.AreaRadius = 12f; a.IsRanged = false;
            a.Windup = 2f; a.Recovery = 0.2f; a.Cooldown = 0f;
            a.Impact = ImpactType.Heavy; a.Damage = 25f; a.BaseAccuracy = 1f; a.StunDuration = 0f; a.StrainOnTarget = 12f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = "strife", Duration = 3f }.Mult(StatId.MoveSpeed, 0.25f) };
        });
    }

    // ------------------------------------------------------------------ Wraith, Monarch, Zola, Primavaeran
    // Asked-for ranges of 8-11 on melee strikes are taken as melee reach (MeleeStrikeRange), as with the other enemy types.

    private static UnitDefinition CreateWraith(GameObject viewPrefab)
    {
        const string c = "Wraith";
        var rend = Action(c, "Rend", a =>
            Attack(a, "rend", "Rend", "basic_attack", range: MeleeStrikeRange, windup: 0.4f, recovery: 0.2f, damage: 6f, accuracy: 1f, stun: 0.2f, strain: 3f, melee: true));
        return Unit(c, u =>
        {
            u.DisplayName = "Wraith"; u.MaxHealth = 30f; u.BaseDodge = 0.1f; u.MoveSpeed = 9f; u.AIProfile = "wraith";
            u.CannotBeRevived = true;   // a storm (Mnemonic Storm) never raises a Wraith
            u.BasicAttack = rend;
            u.Actions = new List<ActionDefinition>();
            u.ViewPrefab = viewPrefab;
        });
    }

    private static UnitDefinition CreateMonarch(GameObject viewPrefab, UnitDefinition wraith)
    {
        const string c = "Monarch";
        var javelin = Action(c, "DivineJavelin", a =>
        {
            Attack(a, "divine_javelin", "Divine Javelin", "basic_attack", range: 17f, windup: 0.5f, recovery: 0.3f, damage: 18f, accuracy: 1f, stun: 0.5f, strain: 9f);
            a.Cooldown = 1f;
        });
        var horde = Action(c, "HordeOfMemories", a =>
        {
            // Up 5m over the windup, four Wraiths below over a 1s channel, down over the recovery (SummonBehavior).
            a.Id = "horde_of_memories"; a.DisplayName = "Horde of Memories"; a.BehaviorId = "summon";
            a.Targeting = TargetType.Self; a.IsRanged = false;
            a.Windup = 1f; a.Recovery = 0.25f; a.Cooldown = 15f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.DisplaceDistance = 5f;   // fly height
            a.ChannelSeconds = 1f; a.ChannelIgnoresDamage = true;
            a.SummonUnit = wraith; a.SummonCount = 4;
        });
        var incineration = Action(c, "Incineration", a =>
        {
            // Up 7m and forward over the windup until the target is within 12m, then a 3s beam: 15 damage a second (BeamBehavior).
            Attack(a, "incineration", "Incineration", "beam", range: 24f, windup: 0.75f, recovery: 0.5f, damage: 15f, accuracy: 1f, stun: 0.2f, strain: 2f);
            a.Cooldown = 12f;
            a.DisplaceDistance = 7f;   // fly height
            a.ChannelSeconds = 3f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("beam_range", 12f), new BehaviorParam("hits_per_second", 4f) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Monarch"; u.MaxHealth = 150f; u.BaseDodge = 0.1f; u.MoveSpeed = 7.5f; u.AIProfile = "monarch";
            u.Passives = new List<string> { Passives.Ascension };
            u.BasicAttack = javelin;
            u.Actions = new List<ActionDefinition> { incineration, horde };
            u.ViewPrefab = viewPrefab;
        });
    }

    private static UnitDefinition CreateZola(GameObject viewPrefab)
    {
        const string c = "Zola";
        var wasteful = Action(c, "WastefulThought", a =>
        {
            // Always on: a 7m dome around Zola adding 5 strain a second to the enemies inside (InnatePassive aura).
            a.Id = "wasteful_thought"; a.DisplayName = "Wasteful Thought"; a.BehaviorId = "aura";
            a.Targeting = TargetType.Self; a.IsRanged = false; a.InnatePassive = true;
            a.Shape = AreaShape.Circle; a.AreaRadius = 7f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.AuraStrainPerSecond = 5f;
        });
        var stomp = Action(c, "Stomp", a =>
        {
            // Everyone within 7m: a heavy hit, stunned and flung 2m up (AreaLiftBehavior).
            a.Id = "stomp"; a.DisplayName = "Stomp"; a.BehaviorId = "area_lift";
            a.Targeting = TargetType.Self; a.Shape = AreaShape.Circle; a.AreaRadius = 7f; a.IsRanged = false;
            a.Windup = 0.7f; a.Recovery = 0.5f; a.Cooldown = 5f;
            a.Impact = ImpactType.Heavy; a.Damage = 21f; a.BaseAccuracy = 1f; a.StunDuration = 1.25f; a.StrainOnTarget = 10f;
            a.DisplaceDistance = 2f;   // knock-up height
        });
        var overload = Action(c, "MentalOverload", a =>
        {
            // Unstoppable through the windup, then a 15m pulse (10m tall) that damages, stuns and strains.
            a.Id = "mental_overload"; a.DisplayName = "Mental Overload"; a.BehaviorId = "area_attack";
            a.Targeting = TargetType.Self; a.Shape = AreaShape.Circle; a.AreaRadius = 15f; a.AreaHeight = 10f; a.IsRanged = false;
            a.Windup = 1.5f; a.Recovery = 1.5f; a.Cooldown = 18f;
            a.Impact = ImpactType.Heavy; a.Damage = 30f; a.BaseAccuracy = 1f; a.StunDuration = 2f; a.StrainOnTarget = 30f;
            a.SelfStatusesDuringWindup = new List<StatusSpec> { UnstoppableWindup() };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Zola"; u.MaxHealth = 220f; u.BaseDodge = 0f; u.BaseBlock = 0.15f; u.MoveSpeed = 5.5f; u.AIProfile = "zola";
            u.BodyRadius = 0.6f;
            u.Actions = new List<ActionDefinition> { overload, stomp, wasteful };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>Unmake The Harm's delayed heal on its target.</summary>
    public const string UnmakingHarm = "unmaking_harm";
    /// <summary>Destiny Closes In landed: Fate Encumbers Its Prey is open at that target. Fate landed: Witness To The End is.</summary>
    public const string FateReady = "fate_ready", WitnessReady = "witness_ready";   // the chain's old follow-up openings (it is linked now)
    /// <summary>Seconds after a chain shot's recovery its follow-up stays open (SkyShotBehavior's "window" keeps the flight up as long).</summary>
    private const float ChainWindow = 1f;

    /// <summary>A follow-up's opening (SelfStatusesOnHit): through 'recovery' and ChainWindow after, never shown.</summary>
    private static StatusSpec ChainOpen(string id, float recovery)
    {
        return new StatusSpec { Id = id, Duration = recovery + ChainWindow, Look = new StatusLook { Hidden = true } };
    }

    // ------------------------------------------------------------------ Exemplar

    /// <summary>
    /// The Exemplar: a gold-adorned knight with a longsword that cycles between melee and range (ExemplarAI, a StanceCycleAI).
    /// Intrepid Advance and Light the Pyre are dash strikes (phantom_strike); Spark the Flame opens Light the Pyre when it lands
    /// (SelfStatusesOnHit, blocked hits included); Piercing Retreat (retreat_strike) and Split Apart The Sky (sky_smite) are
    /// its own behaviors.
    /// </summary>
    private static UnitDefinition CreateExemplar(GameObject viewPrefab)
    {
        const string c = "Exemplar";
        var advance = Action(c, "IntrepidAdvance", a =>
        {
            a.Id = "intrepid_advance"; a.DisplayName = "Intrepid Advance"; a.BehaviorId = "phantom_strike";
            a.Targeting = TargetType.Enemy; a.Range = 9f; a.IsRanged = false;
            a.Windup = 0.5f; a.Recovery = 0.3f; a.Cooldown = 3f;
            a.Impact = ImpactType.Light; a.Damage = 15f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f; a.StrainOnTarget = 7f;
        });
        var pyre = Action(c, "LightThePyre", a =>
        {
            a.Id = "light_the_pyre"; a.DisplayName = "Light the Pyre"; a.BehaviorId = "phantom_strike";
            a.Targeting = TargetType.Enemy; a.Range = 5f; a.IsRanged = false;
            a.Windup = 0.7f; a.Recovery = 0.3f; a.Cooldown = 0f;
            a.Impact = ImpactType.Heavy; a.Damage = 19f; a.BaseAccuracy = 1f; a.StunDuration = 1f; a.StrainOnTarget = 12f;
            a.RequiredStatus = PyreReady; a.ConsumesRequiredStatus = true;   // opened by Spark the Flame landing
        });
        var spark = Action(c, "SparkTheFlame", a =>
        {
            Attack(a, "spark_the_flame", "Spark the Flame", "basic_attack", range: 2f, windup: 0.4f, recovery: 0.2f, damage: 9f, accuracy: 1f, stun: 0.3f, strain: 4f, melee: true);
            a.Cooldown = 2f;
            // Landing it (blocked or not) opens Light the Pyre through the recovery and PyreWindow seconds after.
            a.SelfStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = PyreReady, Duration = 0.2f + PyreWindow } };
            a.LinkedAction = pyre;
        });
        var retreat = Action(c, "PiercingRetreat", a =>
        {
            a.Id = "piercing_retreat"; a.DisplayName = "Piercing Retreat"; a.BehaviorId = "retreat_strike";
            a.Targeting = TargetType.Enemy; a.Range = 7f; a.IsRanged = false;   // the strike's reach
            a.Shape = AreaShape.Line; a.LineWidth = 2f;
            a.Windup = 0.3f; a.Recovery = 0.3f; a.Cooldown = 3f;
            a.Impact = ImpactType.Light; a.Damage = 12f; a.BaseAccuracy = 1f; a.StunDuration = 0.4f; a.StrainOnTarget = 6f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("retreat", 5f) };
        });
        var smite = Action(c, "SplitApartTheSky", a =>
        {
            a.Id = "split_apart_the_sky"; a.DisplayName = "Split Apart The Sky"; a.BehaviorId = "sky_smite";
            a.Targeting = TargetType.Enemy; a.Range = 14f; a.IsRanged = true;   // how far the target can be
            a.Shape = AreaShape.Circle; a.AreaRadius = 5f;
            a.Windup = 0.7f; a.Recovery = 0.5f; a.Cooldown = 3f;
            a.Impact = ImpactType.Light; a.Damage = 16f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f; a.StrainOnTarget = 8f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("blink_range", 8f), new BehaviorParam("height", 2f), new BehaviorParam("min_distance", 4f) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Exemplar"; u.MaxHealth = 90f; u.MaxStrain = 60f; u.BaseDodge = 0.2f; u.MoveSpeed = 9f; u.AIProfile = "exemplar";
            u.BasicAttack = spark;
            u.Actions = new List<ActionDefinition> { advance, pyre, retreat, smite };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>The Exemplar's Spark the Flame landed: Light the Pyre is open.</summary>
    public const string PyreReady = "pyre_ready";
    /// <summary>Seconds after Spark the Flame's recovery that Light the Pyre stays open.</summary>
    private const float PyreWindow = 1f;

    private static UnitDefinition CreatePrimavaeran(GameObject viewPrefab)
    {
        const string c = "Primavaeran";
        var decay = Action(c, "AbstractDecay", a =>
        {
            // A 7m zone left at the point for 4s: 9 damage a second and half move speed for enemies inside (aura, AuraAtTarget).
            a.Id = "abstract_decay"; a.DisplayName = "Abstract Decay"; a.BehaviorId = "aura";
            a.Targeting = TargetType.Position; a.Range = 14f; a.IsRanged = true;
            a.Windup = 0.3f; a.Recovery = 0.5f; a.Cooldown = 0f;
            a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 8f;
            a.Shape = AreaShape.Circle; a.AreaRadius = 7f; a.AuraSeconds = 4f; a.AuraAtTarget = true;
            a.AuraDamagePerSecond = 9f;
            a.AuraStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Decayed, Duration = 4f, AppliesTo = StatusTarget.Enemies }.Mult(StatId.MoveSpeed, 0.5f) };
        });
        var repel = Action(c, "RecurrentRepel", a =>
        {
            a.Id = "recurrent_repel"; a.DisplayName = "Recurrent Repel"; a.BehaviorId = "area_attack";
            a.Targeting = TargetType.Self; a.Shape = AreaShape.Circle; a.AreaRadius = 6f; a.IsRanged = false;
            a.Windup = 0.5f; a.Recovery = 0.5f; a.Cooldown = 8f;
            a.Impact = ImpactType.Light; a.Damage = 10f; a.BaseAccuracy = 1f; a.StunDuration = 0.75f; a.StrainOnTarget = 8f;
            a.Displace = DisplaceMode.AwayFromSource; a.DisplaceDistance = 8f;
        });
        var distortion = Action(c, "Distortion", a =>
        {
            // Teleport up to 20m; a 4m rift where it stood hits and pulls enemies 4m in (DistortionBehavior).
            a.Id = "distortion"; a.DisplayName = "Distortion"; a.BehaviorId = "distortion";
            a.Targeting = TargetType.Position; a.Range = 20f; a.IsRanged = false;
            a.Windup = 0.2f; a.Recovery = 0.5f; a.Cooldown = 10f;
            a.Impact = ImpactType.Light; a.Damage = 15f; a.BaseAccuracy = 1f; a.StunDuration = 0f; a.StrainOnTarget = 5f;
            a.Params = new List<BehaviorParam> { new BehaviorParam("rift_radius", 4f), new BehaviorParam("pull", 4f) };
        });
        var tear = Action(c, "TearApartReality", a =>
        {
            // A 2s windup, then a 5s channel placing 10 delayed explosions spread over a 20m circle (RealityTearBehavior).
            a.Id = "tear_apart_reality"; a.DisplayName = "Tear Apart Reality"; a.BehaviorId = "reality_tear";
            a.Targeting = TargetType.Position; a.Range = 30f; a.IsRanged = true;
            a.Windup = 2f; a.Recovery = 1f; a.Cooldown = 25f; a.StartsOnCooldown = true;
            a.Impact = ImpactType.Light; a.Damage = 18f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f; a.StrainOnTarget = 8f;
            a.Shape = AreaShape.Circle; a.AreaRadius = 20f;
            a.ChannelSeconds = 5f;
            a.ExtraCinematic = true;
            a.Params = new List<BehaviorParam> { new BehaviorParam("explosions", 10f), new BehaviorParam("explosion_delay", 0.5f), new BehaviorParam("explosion_radius", 3f) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Primavaeran"; u.MaxHealth = 110f; u.BaseDodge = 0.15f; u.MoveSpeed = 6f; u.AIProfile = "primavaeran";
            u.Actions = new List<ActionDefinition> { tear, distortion, repel, decay };
            u.ViewPrefab = viewPrefab;
        });
    }

    private static UnitDefinition CreateSniper(GameObject viewPrefab)
    {
        const string c = "Sniper";
        var rifle = Action(c, "RifleShot", a =>
            Attack(a, "sniper_rifle_shot", "Rifle Shot", "basic_attack", range: 14f, windup: 0.6f, recovery: 0.5f, damage: 14f, accuracy: 1f, stun: 0.15f, strain: 5f));
        var snipe = Action(c, "Snipe", a =>
        {
            Attack(a, "sniper_snipe", "Snipe", "snipe", range: 25f, windup: 1.6f, recovery: 0.6f, damage: 45f, accuracy: 1f, stun: 1f, strain: 25f, heavy: true);
            a.Cooldown = 5f;
        });
        var marking = Action(c, "MarkingShot", a =>
        {
            Attack(a, "sniper_marking_shot", "Marking Shot", "basic_attack", range: 18f, windup: 0.6f, recovery: 0.4f, damage: 10f, accuracy: 1f, stun: 0.2f, strain: 4f);
            a.Cooldown = 10f;
            a.TargetStatusesOnHit = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Marked, Duration = 8f }.Add(StatId.IncomingAccuracy, 0.25f).Add(StatId.Dodge, -0.25f) };
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Hidden, Duration = 4f }.With(StatusFlags.Untargetable | StatusFlags.BreaksOnDamage) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Sniper"; u.MaxHealth = 85f; u.BaseDodge = 0.15f; u.MoveSpeed = 6f; u.AIProfile = "sniper";
            u.BasicAttack = rifle;
            u.Actions = new List<ActionDefinition> { snipe, marking };
            u.ViewPrefab = viewPrefab;
        });
    }

    private static UnitDefinition CreateAssassin(GameObject viewPrefab)
    {
        const string c = "Assassin";
        var strike = Action(c, "Strike", a =>
            Attack(a, "assassin_strike", "Strike", "basic_attack", range: MeleeStrikeRange, windup: 0.3f, recovery: 0.3f, damage: 15f, accuracy: 1f, stun: 0.3f, strain: 7f, melee: true));
        var polystep = Action(c, "Polystep", a =>
        {
            a.Id = "polystep"; a.DisplayName = "Polystep"; a.BehaviorId = "blink";
            a.Targeting = TargetType.Position; a.Range = 12f; a.IsRanged = false;
            a.Windup = 0.5f; a.Recovery = 0.25f; a.Cooldown = 6f;
            a.Damage = 0f; a.StunDuration = 0f;
        });
        var hidden = Action(c, "HiddenStrike", a =>
        {
            // Phantom Strike's dash (Range is its reach), hidden from enemies while it winds up.
            Attack(a, "hidden_strike", "Hidden Strike", "phantom_strike", range: 18f, windup: 0.9f, recovery: 0.5f, damage: 24f, accuracy: 1f, stun: 0.5f, strain: 12f, melee: true);
            a.Cooldown = 11f;
            a.SelfStatusesDuringWindup = new List<StatusSpec> { new StatusSpec { Id = StatusIds.Hidden }.With(StatusFlags.Untargetable) };
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Assassin"; u.MaxHealth = 90f; u.BaseDodge = 0.3f; u.MoveSpeed = 8.5f; u.DashDistance = 3.5f; u.AIProfile = "assassin";
            u.BasicAttack = strike;
            u.Actions = new List<ActionDefinition> { hidden, polystep };
            u.ViewPrefab = viewPrefab;
        });
    }

    private static UnitDefinition CreateSkirmisher(GameObject viewPrefab)
    {
        const string c = "Skirmisher";
        var strike = Action(c, "Strike", a =>
            Attack(a, "skirmisher_strike", "Strike", "basic_attack", range: MeleeStrikeRange, windup: 0.3f, recovery: 0.3f, damage: 15f, accuracy: 1f, stun: 0.3f, strain: 7f, melee: true));
        var flow = Action(c, "FlowingDeath", a =>
        {
            // Each one in a row winds up 0.1s faster, down to 0.1s (FlowingDeathBehavior).
            Attack(a, "flowing_death", "Flowing Death", "flowing_death", range: MeleeStrikeRange, windup: 0.5f, recovery: 0.1f, damage: 8f, accuracy: 1f, stun: 0.2f, strain: 4f, melee: true);
            a.StrainOnSelf = 5f;   // what keeps it from going on forever: the Skirmisher backs off to rest at high strain
            a.IsFollowup = true;
        });
        var currents = Action(c, "MentalCurrents", a =>
        {
            SelfBuff(a, "mental_currents", "Mental Currents", "self_buff", windup: 0.1f, recovery: 0f, cooldown: 6f,
                new StatusSpec { Id = StatusIds.MentalCurrents, Duration = 2f }.Add(StatId.Dodge, 0.5f).Mult(StatId.MoveSpeed, 1.4f));
            a.SelfStatusesOnWindup = true;
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Skirmisher"; u.MaxHealth = 110f; u.BaseDodge = 0.25f; u.MoveSpeed = 7.5f; u.AIProfile = "skirmisher";
            u.BasicAttack = strike;
            u.Actions = new List<ActionDefinition> { flow, currents };
            u.ViewPrefab = viewPrefab;
        });
    }

    private static UnitDefinition CreateHealer(GameObject viewPrefab)
    {
        const string c = "Healer";
        var repel = Action(c, "Repel", a =>
        {
            a.Id = "repel"; a.DisplayName = "Repel"; a.BehaviorId = "repel";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Line; a.Range = 15f; a.LineWidth = 6f; a.IsRanged = true;
            a.Windup = 0.5f; a.Recovery = 0.3f;
            a.Impact = ImpactType.Light; a.Damage = 11f; a.BaseAccuracy = 1f; a.StunDuration = 0.2f; a.StrainOnTarget = 5f;
            a.DisplaceDistance = 8f;   // the knockback
            a.StrainOnSelf = 10f;      // no cooldown, so strain is what paces it
        });
        var deluge = Action(c, "DelugeOfCreation", a =>
        {
            a.Id = "deluge_of_creation"; a.DisplayName = "Deluge of Creation"; a.BehaviorId = "charged_heal";
            a.Targeting = TargetType.Ally; a.Range = 15f; a.IsRanged = false;
            a.Windup = 0f; a.Recovery = 0.5f; a.Cooldown = 1f;
            a.Damage = 0f; a.StunDuration = 0f; a.Heal = 10f;
            a.IsCharge = true; a.MaxChargeSeconds = 3f; a.ChargeStrainPerSecond = 20f; a.ChargeHealMultiplier = 3f;   // 10 -> 30 at full charge
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Healer"; u.MaxHealth = 80f; u.BaseDodge = 0.1f; u.MoveSpeed = 6f; u.AIProfile = "healer";
            u.BasicAttack = repel;
            u.Actions = new List<ActionDefinition> { deluge };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>The Caster: the old Gunner reworked. Kinetic Blast is its Rifle Shot with a small knockback.</summary>
    private static UnitDefinition CreateCaster(GameObject viewPrefab)
    {
        const string c = "Caster";
        var blast = Action(c, "KineticBlast", a =>
        {
            Attack(a, "kinetic_blast", "Kinetic Blast", "basic_attack", range: 14f, windup: 0.6f, recovery: 0.5f, damage: 14f, accuracy: 1f, stun: 0.15f, strain: 5f);
            a.Displace = DisplaceMode.AwayFromSource; a.DisplaceDistance = 3f;
        });
        var distort = Action(c, "DistortSpace", a =>
        {
            a.Id = "distort_space"; a.DisplayName = "Distort Space"; a.BehaviorId = "area_attack";
            a.Targeting = TargetType.Position; a.Shape = AreaShape.Circle; a.Range = 10f; a.AreaRadius = 1.5f; a.IsRanged = true;   // 3 wide
            a.Windup = 0.6f; a.Recovery = 0.5f; a.Cooldown = 6f;
            a.Impact = ImpactType.Heavy; a.Damage = 17f; a.BaseAccuracy = 1f; a.StunDuration = 0.6f; a.StrainOnTarget = 12f;
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Caster"; u.MaxHealth = 80f; u.BaseDodge = 0.15f; u.BaseBlock = 0f; u.MoveSpeed = 6f; u.AIProfile = "caster";
            u.BasicAttack = blast;
            u.Actions = new List<ActionDefinition> { distort };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>The Brutebeast: the old Brawler reworked. Ravage is its Heavy Strike plus a follow-up; Charge pins enemies on walls.</summary>
    private static UnitDefinition CreateBrutebeast(GameObject viewPrefab)
    {
        const string c = "Brutebeast";
        var followup = Action(c, "RavageFollowup", a =>
        {
            // 50% more windup, recovery and damage than Ravage. Open for a moment after Ravage (RequiredStatus).
            Attack(a, "ravage_followup", "Ravage Follow-up", "basic_attack", range: MeleeStrikeRange, windup: 1.35f, recovery: 1.05f, damage: 42f, accuracy: 1f, stun: 0.8f, strain: 25f, heavy: true, melee: true);
            a.RequiredStatus = StatusIds.RavageReady; a.ConsumesRequiredStatus = true;
        });
        var ravage = Action(c, "Ravage", a =>
        {
            Attack(a, "ravage", "Ravage", "basic_attack", range: MeleeStrikeRange, windup: 0.9f, recovery: 0.7f, damage: 28f, accuracy: 1f, stun: 0.8f, strain: 25f, heavy: true, melee: true);
            // The follow-up's window: through the recovery and RavageWindow seconds after.
            a.SelfStatuses = new List<StatusSpec> { new StatusSpec { Id = StatusIds.RavageReady, Duration = 0.7f + RavageWindow } };
            a.LinkedAction = followup;
        });
        var charge = Action(c, "Charge", a =>
        {
            a.Id = "charge"; a.DisplayName = "Charge"; a.BehaviorId = "charge";
            a.Targeting = TargetType.Position; a.Range = 9f; a.IsRanged = false;   // Range: how far it runs
            a.Windup = 0.6f; a.Recovery = 0.8f; a.Cooldown = 8f;
            a.Impact = ImpactType.Heavy; a.Damage = 30f; a.BaseAccuracy = 1f; a.StunDuration = 1.25f; a.StrainOnTarget = 25f;   // on a wall hit only
            a.StrainOnSelf = 10f;
        });
        return Unit(c, u =>
        {
            u.DisplayName = "Brutebeast"; u.MaxHealth = 130f; u.BaseDodge = 0.05f; u.BaseBlock = 0.2f; u.MoveSpeed = 7.5f; u.AIProfile = "brutebeast";
            u.BasicAttack = ravage;
            u.Actions = new List<ActionDefinition> { followup, charge };
            u.ViewPrefab = viewPrefab;
        });
    }

    /// <summary>Seconds after Ravage's recovery its follow-up stays open.</summary>
    private const float RavageWindow = 1f;

    /// <summary>Reach of the enemy types' melee strikes (asked for as 10 and 9 range, which no melee strike here has; see notes).</summary>
    private const float MeleeStrikeRange = 1.8f;

    // ------------------------------------------------------------------ helpers

    /// <summary>Classes whose ability assets are keyed "Class/File" in ActionPatches and Descriptions, since they share file names
    /// with squad abilities they copy (the Sniper's Snipe is not the Sharpshooter's).</summary>
    private static readonly HashSet<string> QualifiedClasses = new HashSet<string> { "Sniper", "Assassin", "Skirmisher", "Healer", "Caster", "Brutebeast", "Wraith", "Monarch", "Zola", "Primavaeran", "Exemplar",
                                                                                     "Deliverance", "Syne", "Alio", "Revl", "Wex", "Monolith", "Hedron", "Stellation", "Infinite", "Howler", "Matriarch" };

    /// <summary>The folder name a class's abilities (under Assets/Actions) and unit (under Assets/Units) are in: the Fighter's
    /// were moved from Melee to Fighter. Folders may sit anywhere below those (Actions/Player Units/Tank): the builder finds them
    /// by name (CombatTestSceneBuilder.GetOrCreate).</summary>
    private static string ActionFolder(string cls) { return cls == "Melee" ? "Fighter" : cls; }

    private static ActionDefinition Action(string cls, string file, System.Action<ActionDefinition> init)
    {
        string key = QualifiedClasses.Contains(cls) ? cls + "/" + file : file;
        var a = CombatTestSceneBuilder.GetOrCreate<ActionDefinition>("Assets/Actions/" + ActionFolder(cls) + "/" + file + ".asset", x => { init(x); ApplyWeakpoints(x); x.DataVersion = DataVersion; });
        if (a.DataVersion < DataVersion)
        {
            if (a.DataVersion < PatchBaseline)
            {
                CombatTestSceneBuilder.ResetToDefaults(a);
                init(a);
                ApplyWeakpoints(a);
                a.Description = "";   // refilled below with the current text
            }
            else Upgrade(a, key, a.DataVersion, ActionPatches);
            a.DataVersion = DataVersion;
            CombatTestSceneBuilder.MarkDirty(a);
        }
        ApplyDescription(a, key);
        ApplyVisuals(a);
        return a;
    }

    /// <summary>Apply each patch newer than 'from', oldest first, to the asset filed under 'key'.</summary>
    private static void Upgrade<T>(T asset, string key, int from, Dictionary<int, Dictionary<string, System.Action<T>>> patches)
    {
        for (int v = from + 1; v <= DataVersion; v++)
        {
            Dictionary<string, System.Action<T>> forVersion;
            System.Action<T> patch;
            if (patches.TryGetValue(v, out forVersion) && forVersion.TryGetValue(key, out patch)) patch(asset);
        }
    }

    /// <summary>Universal Block (one of the two UnitDefinition.Universal options): a stun-proof guard paid for in strain.</summary>
    public static ActionDefinition UniversalBlock()
    {
        return Action("Universal", "Block", a =>
        {
            // The guard goes up as the order starts and lasts through the recovery; one extra tick covers the tick
            // the instant windup takes to resolve.
            SelfBuff(a, "block", "Block", "block", windup: 0f, recovery: BlockSeconds, cooldown: 0f,
                new StatusSpec { Id = StatusIds.Blocking, Duration = BlockSeconds + BattleSimulation.TickLength }.Add(StatId.Block, 0.5f).Mult(StatId.StunTaken, 0.5f));   // stuns on it last half as long
            a.SelfStatusesOnWindup = true;
            a.StrainOnSelf = 20f;
            a.IsFollowup = true;
            a.CanTranscend = true; a.TranscendStrain = 15f;   // 100% block, stun immune, and heavy hits don't put it on cooldown
        });
    }

    /// <summary>Universal Dash (key G, every unit has it): slide toward a point at dodge speed and reach, paid for in strain.</summary>
    public static ActionDefinition UniversalDash()
    {
        return Action("Universal", "Dash", a =>
        {
            a.Id = "dash"; a.DisplayName = "Dash"; a.BehaviorId = "dash";
            a.Targeting = TargetType.Position; a.IsRanged = false;
            a.Range = 1000f;   // any point: the dash goes as far as the unit's dash distance that way (DashDestination)
            a.Windup = 0f; a.Recovery = 0f; a.Cooldown = 0f;
            a.Damage = 0f; a.StunDuration = 0f;
            a.StrainOnSelf = 20f;
            a.CanTranscend = true; a.TranscendStrain = 15f;   // further and much faster
        });
    }

    /// <summary>Gives a unit definition the universal Block and Dash if it lacks them (an older asset may hold Dash as its
    /// one universal option: that becomes Block, and Dash gets its own slot).</summary>
    public static void EnsureUniversal(UnitDefinition u)
    {
        if (u == null) return;
        if (u.Makina)   // no Block, no Dash
        {
            if (u.Universal != null || u.Dash != null) { u.Universal = null; u.Dash = null; CombatTestSceneBuilder.MarkDirty(u); }
            return;
        }
        var block = UniversalBlock();
        var dash = UniversalDash();
        // A class's own guard in the Block slot (the Duelist's Unsigned Rebuttal) stays there.
        if (u.Universal != null && u.Universal != block && ActionBehaviors.Get(u.Universal.BehaviorId).TakesBlockSlot) block = u.Universal;
        if (u.CannotBlock) block = null;   // no guard at all (the Howler)
        if (u.Universal == block && u.Dash == dash) return;
        u.Universal = block;
        u.Dash = dash;
        CombatTestSceneBuilder.MarkDirty(u);
    }

    /// <summary>Fills in the hover text for an ability if it has none yet, or still has an older default from
    /// OldDescriptions (text edited in the Inspector is never overwritten).</summary>
    public static void ApplyDescription(ActionDefinition a, string key)
    {
        string text; string[] old;
        if (a == null || !Descriptions.TryGetValue(key, out text) || a.Description == text) return;
        bool stale = OldDescriptions.TryGetValue(key, out old) && System.Array.IndexOf(old, a.Description) >= 0;
        if (!string.IsNullOrEmpty(a.Description) && !stale) return;
        a.Description = text;
        CombatTestSceneBuilder.MarkDirty(a);
    }

    private static readonly Dictionary<string, string> Descriptions = new Dictionary<string, string>
    {
        // Sharpshooter
        { "RifleShot", "Basic ranged attack. Always available." },
        { "Snipe", "Enter an aiming stance and snipe a target. Cancels if the target leaves line of sight." },
        { "Snapshot", "Quickly enter a sniping stance and fire a shot. Fast, but less accurate." },
        { "TakeAim", "Take aim for a while. The first enemy that starts an action within Snipe's range and sight gets sniped as a reaction. You can keep acting while aiming." },
        { "MarkingShot", "Fire a shot that marks the target (attacks hit it more easily) and become undetectable for a short time. Taking damage reveals you." },
        { "TrackingShot", "Enter intense focus, tracking your target. If you aren't interrupted by damage or crowd control, fire a shot that pierces terrain and some of their block." },
        { "Retaliate", "Increase dodge chance and dodge distance. Gain a free Snapshot at every attacker you dodge." },
        { "SkywardDemise", "Leap forward and high into the air and hover there, dealing more damage. You can act but not move up there. Using an ability from the air ends the hover once it lands; taking damage knocks you down, with fall damage." },
        { "Flickershots", "Fire a quick shot. Follow-up: shoot the same target up to two more times right after, cooldown or not." },
        { "Trap", "Toss out a trap that arms after a short delay. The first enemy to step in is immobilized and marked." },
        { "Flurry", "Enter a Flurry: much faster actions and more dodge, but every ability except your basic attack is locked." },
        { "PierceTheWound", "Fire a fast shot that deals double damage if the target is stunned." },
        { "Extricate", "Fire a heavy shot whose recoil blasts you backwards, away from the target." },
        { "MarkOfTheUnmaker", "Fire a shot that applies a stack of Unmake. Once the target has enough stacks, they are spent instead: the target is Fated, then Unravels, whatever its strain. Transcend: you are hidden while you wind up." },
        // Melee Fighter
        { "Slash", "Basic melee attack. Always available." },
        { "RapidSlices", "Quick melee attack that costs strain. Follow-up: press Space to slice again. Slicing the same target again costs less strain, for several more slices." },
        { "SteadyStrikes", "A deliberate, steady melee strike. Transcend: an empowered blow that always hits and pierces some of the target's block." },
        { "EvasiveStrike", "Melee attack. Increases your dodge while you swing and for a short time afterwards." },
        { "BattleTrance", "Briefly enter a trance: sheds strain and speeds up your actions. Enables Final Cut and Fatebreak. Can't be used during Wrath." },
        { "Wrath", "Enter Wrath: your abilities cost no strain and deal more damage, but you can't Block. Can't be used during Battle Trance, and Battle Trance can't be used during Wrath." },
        { "Fatebreak", "Trance or Wrath only, and ends it. Heavily slows the target while you wind up, then strikes it with a massive blow that knocks it far back." },
        { "PraasTruth", "A powerful melee blow that costs a lot of strain. It can take you past max strain, but then you Unravel as soon as it lands. Transcend (hold its key): no windup, for double the strain." },
        { "EtchingOfVoracity", "Sacrifice health to shed strain." },
        { "LethalPrescience", "A slow, deliberate strike that deals triple damage to a stunned target." },
        { "SwiftEngagement", "An incredibly fast strike that costs strain." },
        { "FinalCut", "Trance or Wrath only. A finishing blow that deals more damage the more health the target is missing. A kill extends your Trance or Wrath." },
        // Tank
        { "MaceStrike", "Basic melee attack. Always available." },
        { "ShieldSlam", "Heavy shield blow: a long stun that interrupts windups and builds strain." },
        { "ChainHook", "Hook an enemy and drag them to you, stunning them briefly." },
        { "Shockwave", "Slam the ground, stunning every enemy around you and building their strain." },
        { "Bash", "Shove enemies in front of you back and damage them. Anyone driven into a wall takes double damage and stun." },
        { "BehemothsArrival", "Blink to a point and slam down: every enemy nearby takes a heavy hit, is stunned and is knocked into the air, taking fall damage when it lands." },
        { "Sanctity", "Emit a brief dome of protection around you. Projectiles headed into it are drawn to you, and melee attacks on allies inside it hit you instead." },
        { "HereticsAscent", "Grab a target, interrupting and stunning it, and carry it up into the air. After a moment at the top, slam it into the ground behind you: it takes fall damage and is stunned. You land unhurt, but taking damage on the way up drops you both, stunned, and you both take fall damage." },
        { "Brace", "Raise your guard for extra block and become immune to stun (except Unravel). Hits don't wear it down." },
        { "Subjugate", "Become Unstoppable while you wind up (no stun or interrupt can stop you, except Unravel), then grab a target, stunning it and carrying it with you. While you hold it you are immune to stun and can only move, and you headbutt it again and again; after each headbutt you can let go early. When you let go or the stun ends, pick a direction and wind up a short throw that hurls it away." },
        { "SubjugateHeadbutt", "Subjugate's headbutt at the unit you are holding." },
        { "TorrentOfStrife", "Emit a wave of strife in front of you, adding strain to every enemy it hits." },
        { "PhantomStrike", "Phase to the target, straight through walls and cover, and slash it, marking it (attacks hit it more easily)." },
        { "Mesmerize", "Drastically raise your dodge for a moment. The first attack on you is countered before any dodge, blinking you to the attacker for a flurry of rapid strikes." },
        { "MesmerStrike", "Mesmerize's counter: a rapid strike at the attacker you dodged." },
        { "AMillionCuts", "Dash to a target and strike it many times in quick succession, each strike a small hit and a brief stun. Once started it can't be cancelled (damage on you still breaks it)." },
        { "Polystep", "Blink to a point." },
        { "TheEndlessHunt", "Slow the target's actions while you wind up (Fated), then blink to it. Doesn't need line of sight." },
        { "You", "Attach a chain to an enemy. If it ends up too far from you by any means, it is yanked back after a short delay, taking damage and a stun." },
        { "CognitiveBurden", "Take some of an ally's strain onto yourself and become Burdened. The first hit an enemy lands on you while Burdened hands them that strain, and Burdened ends." },
        { "Banishment", "Punch an enemy extremely high into the air: it falls back down and takes the fall damage." },
        { "Savior", "Dash to an ally, granting them Block, while you wind up a stomp that damages, stuns and pushes away every enemy around you." },
        { "DeathSentence", "Wind up (losing sight of the target breaks it), then telekinetically grab the enemy and channel, pulling it to you. An airborne target is instead slammed straight to the ground, far faster, and takes extra fall damage." },
        { "RegenerationSeal", "Etch a healing seal onto an ally: it heals them over time. If they take damage the seal breaks, ending the heal early but stunning the attacker." },
        { "RecollectionsOfSelf", "Summon two Wraiths beside you. They fight on your side by themselves, going for the nearest enemy with Rend." },
        { "UnmakeTheHarm", "Target an ally or yourself: after a delay they heal, more the more health they are missing." },
        { "Soulseeker", "Fire a shot and project your mind into it, beginning a CHANNEL. While channeling, send the bullet on several times to an enemy it can see (not the one it just hit), each a moment after the last, damaging and stunning each one." },
        { "RefractionCloak", "Become Hidden: enemies can't target you. Taking damage ends it early." },
        { "DestinyClosesIn", "Rise into the air over the windup and fire a shot that MARKS the target. Linked to Fate Encumbers Its Prey: it can be used straight after, at any target." },
        { "FateEncumbersItsPrey", "Linked from Destiny Closes In (only straight after it): fire another shot that makes the target FATED, its actions heavily slowed. Linked to Witness To The End." },
        { "WitnessToTheEnd", "Linked from Fate Encumbers Its Prey (only straight after it): fire a final heavy shot that also deals part of the target's missing health as damage, then come back down." },
        { "Trammels", "Ensnare enemies at the target area, dealing damage and ROOTING them." },
        { "MinutesTurnToCenturies", "Target an ally or yourself, slowing their actions during the windup before relieving much of their strain." },
        { "TrueInversion", "Channel to invert an ally's mind: while it lasts, any strain they would gain they lose instead. Any damage on you breaks the channel." },
        { "DreadfulFixation", "Set a piercing gaze on a target, ROOTING them. No hit roll." },
        { "CripplingPursuit", "Dash to a target location and load your weapon with special rounds for a short while. You deal less damage during this time, but damage you deal CRIPPLES: slower movement, shorter dodges, and no dashes." },
        { "MentalWeapon", "Fire a shot at an ally, storing a bullet in their mind: MENTAL WEAPON. If they deal single-target damage while it lasts, the bullet fires out a moment later, dealing heavy damage to their target and stunning." },
        // Paradigm User
        { "Spark", "Basic ranged spell. Always available." },
        { "WitheringEnd", "Channel cognitive decay on a target while they stay in your sight, dealing damage over time and slowing their movement. If the channel runs its course, a final heavy burst damages and stuns them. Damage on you breaks the channel." },
        { "Madness", "Afflict an enemy or an ally with MADNESS: more damage, much faster actions and faster movement, but they can only use their basic attack, again and again, on the nearest enemy. Without a basic attack, they gain Wild Swing, a weak, inaccurate melee attack, for as long as it lasts." },
        { "WildSwing", "A weak, inaccurate melee swing, lent by MADNESS to a unit with no basic attack." },
        { "TermoulsMonolith", "Summon a Makina, The Monolith, which drops from the sky onto the target point at once, crashing down on nearby enemies and knocking them into the air. Targeted abilities used on a Makina go on half their cooldown." },
        { "KarraermsHedron", "Summon a Makina, The Hedron, in front of you, which at once charges the way you aimed, dragging enemies with it. Targeted abilities used on a Makina go on half their cooldown." },
        { "SchalysConvextion", "Summon a Makina, The Stellation, at the target point, which at once bursts there, IMMOBILIZING nearby enemies. Enemies near it take damage over time and move slower. Targeted abilities used on a Makina go on half their cooldown." },
        { "MongeAmperesPerfection", "Summon a Makina, The Infinite, at the target point. Enemies that touch it are pulled in, VOIDED, then tossed out, taking damage and stunned. Targeted abilities used on a Makina go on half their cooldown." },
        { "Infinite/ImperfectApotheosis", "Always on: an enemy that touches The Infinite is violently pulled into it and VOIDED, then tossed out in a random direction, taking heavy damage and stunned." },
        { "Infinite/Beckon", "Target an enemy: the next time it can act, it is forced to walk toward The Infinite for a moment." },
        { "Stellation/Dereliction", "Always on: enemies near The Stellation take damage over time and move slower." },
        { "Stellation/Outburst", "The Stellation dashes to a point and bursts, briefly IMMOBILIZING nearby enemies." },
        { "Monolith/CrashDown", "The Monolith rises diagonally into the air above the target point, then crashes straight down onto it, damaging and stunning nearby enemies and knocking them into the air. Damage while it is up knocks it out of the air." },
        { "Hedron/Massacre", "The Hedron charges in a direction, damaging enemies it hits and dragging them along." },
        { "Hedron/Omen", "The Hedron rises, then blinks to the target point, pulling nearby enemies toward it and stunning them." },
        { "Monostep", "A fast dash, straight through walls and cover, then a burst of movement speed." },
        { "ImpendingDemise", "A quick melee strike that makes the target FATED (far slower actions) and reveals weakpoints." },
        { "ADuet", "Dash to an enemy, straight through walls and cover, and strike them. If the strike breaks a weakpoint, this ability's cooldown resets." },
        { "OpeningTheorem", "Dash to an enemy, straight through walls and cover, strike them, then bound into the air past them. Follow up quickly with Conjecture." },
        { "Conjecture", "Follow-up to Opening Theorem: dash through enemies, walls and cover, making each enemy in the way FATED and slashing them in quick succession, once for each weakpoint they have. Each slash breaks a weakpoint." },
        { "ClearAndSteady", "Steady yourself: the next ability you use soon after has no windup." },
        { "Feint", "Feint at a target, making them Block. If they can't act or can't Block when it lands, they gain strain instead." },
        { "ThirdIntention", "Gain INTENTION: your next two abilities soon after have no recovery." },
        { "Breakthrough", "Stab in a line, damaging enemies." },
        { "Contempt", "Dash to an enemy and IMMOBILIZE them. Against your NEMESIS, it lasts longer." },
        { "Countersign", "Apply COUNTERSIGN to an enemy. The next time they deal damage to an ally, you blink in front of that ally and take the hit instead. Against your NEMESIS, the hit meets your free parry." },
        { "WrathfulReflection", "Shield an ally or yourself. While the shield holds, half of the damage and stun they take is reflected back at the attacker a moment later." },
        { "CompositionsOfDestruction", "Send out a slow projectile that damages the first enemy it meets. If it is teleported or displaced, it explodes in a wide area once the move is over." },
        { "StrangeAxis", "Inscribe an area into a new axis of reality: damage anyone inside takes costs no health, but most of it is added as strain." },
        { "Obstruction", "Raise a wall that blocks line of sight and CRIPPLES enemies passing through it. Hold R to turn it while placing it." },
        { "Vipers", "Release a burst of homing barbs all at once." },
        { "Divulge", "Fire a projectile that travels in a straight line and deals damage." },
        { "Devour", "Rip into the target, dealing damage and gaining HYSTERIA." },
        { "Overcompute", "Fire a swarm of homing projectiles at a target. They home onto that target only." },
        { "Repress", "Unleash a cone-shaped shockwave, dealing damage and knocking enemies back." },
        { "Measurement", "MARK an enemy and heavily slow their movement." },
        { "Unleash", "Shunt Strain into a shockwave around you, stunning enemies and adding strain to them." },
        { "FrayTheMind", "Fire a projectile in a direction while knocking yourself the opposite way." },
        { "Rampage", "Dash in a direction, damaging every enemy in your path. Each enemy struck gives HYSTERIA." },
        { "Neurosis", "At maximum Strain, become UNSTOPPABLE and transform into Diverged form." },
        { "ShatteredMind", "At maximum HYSTERIA, as soon as you can act: become UNSTOPPABLE, then INSANE until Composed again." },
        { "Regression", "When your Strain runs out in Diverged form, become UNSTOPPABLE and transform back into Composed form." },
        { "Perplexity", "Fire a slow, large projectile that damages and stuns." },
        { "Collapse", "Dash to a location and stun enemies in an area." },
        { "Paranoia", "Channel on an enemy, raising their strain while lowering yours and CRIPPLING them for the duration of the channel." },
        { "Exort", "Gain an aura that lowers your strain and raises the strain of nearby enemies." },
        { "ControlledBurst", "Fire a shotgun blast of homing projectiles in a direction." },
        { "HowlingEnd", "Charge up a blast, growing its range, damage, knockback and stun. Release it to damage enemies in a line and knock them back." },
        { "Berserk", "Become UNSTOPPABLE during the windup, then perform Blind Rampage several times at random in the area around you." },
        { "BlindRampage", "Dash in a direction, damaging enemies and allies hit. Gain HYSTERIA for each unit hit." },
        { "Withdrawal", "Channel, exposing weakpoints on yourself while you do, and shed strain." },
        { "MadnessSpillsForth", "Gain HYSTERIA during the windup, then dash at the nearest target, ally or enemy, and strike them several times with your basic attack at increased action speed, chasing them as you go." },
        { "Feast", "Take a massive bite out of an enemy, dealing more damage the more health they are missing. If you kill them, you heal and gain HYSTERIA." },
        { "ShatterTheFoundations", "Perform a strong melee attack and gain HYSTERIA. Transcend to deal more damage and gain more HYSTERIA." },
        { "MiserableCacophony", "Heal and raise your strain and the strain of nearby allies. Casts itself when you take damage while it is off cooldown." },
        { "Porcupine", "Channel and continually release homing projectiles. Follow up once to cast it again with double the channel time." },
        { "PorcupineRecast", "Follow-up to Porcupine: channel and release homing projectiles for twice as long." },
        { "WretchedVisions", "Charge, raising your strain and gaining HYSTERIA over time. Release a huge shockwave that stuns enemies. At maximum strain it releases itself and NEUROSIS follows." },
        { "Simplicity", "Enter a meditative state: shed strain over time and gain HASTE, but every ability except your basic attack is disabled." },
        { "Agitation", "Channel a barrage of projectiles that fly in a straight line at an enemy's current position." },
        { "ScepterOfTyranny", "Blink an ally or enemy to a point near where they stand. Links to Scepter of Neglect." },
        { "ScepterOfNeglect", "Linked from Scepter of Tyranny: an ally or enemy gains faster actions and weakpoints. Links to Scepter of Insanity." },
        { "ScepterOfInsanity", "Linked from Scepter of Neglect: afflict an ally or enemy with MADNESS, after which Scepter of Tyranny goes on cooldown." },
        { "SpatialChrysalis", "Apply VOIDED to an ally or enemy and channel: they can do nothing and nothing can touch them. When the channel ends or is broken, they return and are stunned." },
        { "CrossBeyondThresholds", "Blink a long way and mark where you stood. Gain action speed for a while; taking damage or dashing in that time sends you back to the mark." },
        { "StrideInUnison", "Blink to a point, taking every nearby ally with you, each keeping its place relative to you. Transcend: nearby enemies come too." },
        { "Counterpoise", "Inscribe an area on the ground: briefly, every ally within it has full Block." },
        { "GraspAndImpel", "Pull an ally to you and hold them: they can't act, and you can only move or throw them. Thrown, they gain a shield and fly out, stopping at the first enemy they strike, dealing heavy damage and stunning them." },
        { "Impel", "The throw: the ally flies out in a straight line, stopping at the first enemy they strike." },
        { "Fissure", "Stomp the ground, sending a slow crack through the earth along a line: every enemy it reaches is knocked into the air, damaged and stunned." },
        { "DelayedCrush", "Strike an enemy, knocking them away and RUPTURING them. When RUPTURED runs out, they take a heavy blow and are stunned." },
        { "Rupture", "Delayed Crush's blow, when RUPTURED runs out." },
        { "GiftOfThought", "Channel your mind into an ally: while it lasts, they are HASTED, acting faster. Any damage on you breaks the channel." },
        { "Supersede", "Swap the places of two units: pick one, then the other, both within range. Swapped enemies gain a weakpoint; swapped allies briefly act faster." },
        { "PressurePoints", "Break some of an enemy's weakpoints, from any side. An enemy with none is pushed away instead." },
        { "FiniteBlade", "A melee slash that opens a weakpoint on its target." },
        { "Incoherency", "A quick melee strike that stuns, strains, and opens a weakpoint." },
        { "Gouge", "Dash in a line, hitting every enemy in the way and breaking one of their weakpoints, from any side." },
        { "RecursiveSeverance", "A brutal slash, linked to itself: use it again and again in a row, on any target, and each one deals more damage and costs more strain than the last." },
        { "GrazeThePrecipice", "Dash. Every other ability comes off cooldown, and weakpoints open on you." },
        { "UnsignedRebuttal", "The Duelist's Block. After the windup, parry briefly: no damage, no stun. Parrying a hit sheds strain, skips the recovery, and opens a follow-up: another parry with no windup. No cooldown; Transcended, no windup but a cooldown." },
        { "Vindication", "Gain HASTE for a moment. If your NEMESIS is near, instantly teleport to its far side." },
        { "QuellTheUproar", "Nearby enemies are heavily slowed and pushed away. Your NEMESIS is slowed but not pushed." },
        { "Mindmeld", "Cleanse every debuff from an ally (not a stun). If they are recovering, their recovery ends at once." },
        { "TheoryOfDisplacement", "Pick two units in range: they are displaced toward each other. Transcend to displace them away from each other instead." },
        { "Summation", "Dash to an enemy, open weakpoints on them, and make them FATED (far slower actions) for as long." },
        { "Splinters", "Lodge a splinter in reality in an enemy: a stack of SPLINTER. When they become UNRAVELED, each SPLINTER deals extra damage and stuns them longer." },
        { "BanefulDomain", "Create a zone that damages enemies inside, more the longer it stays up. Casting this again while the zone is up renews it, for extra strain." },
        { "Mindshatter", "Deal heavy damage to a target. Transcend: extra damage for each point of strain on the target and on you, and you UNRAVEL right after." },
        { "Reconstruct", "Heal an ally and move them away from the nearest enemy." },
        { "RiftLine", "Deal damage in a line that pierces terrain and some of the target's block." },
        { "Stutter", "A near-instant jolt that interrupts the target's windup or charge, and breaks their Block: it comes down and can't be used for a while. Deals no damage and costs you strain." },
        { "LanceOfDestiny", "Charge: start charging (strain builds while you do; any damage breaks it), then aim and release. The lance hits the first enemy in its path; its damage and stun grow with charge time." },
        { "Cataclysm", "After a long channel, deal heavy damage in a huge area and stun. Any stun breaks the channel." },
        { "Chronosphere", "Channel: a sphere around you that slows enemies' actions. You can't act or cancel it while channeling, and any damage or stun breaks it." },
        { "SecondMind", "Speed up an ally's actions, or slow an enemy's. No hit roll." },
        { "WrinklesOfReality", "Pick an ally, an enemy or yourself, then a point near them: they teleport there. No hit roll." },
        { "Amblivate", "Stun an enemy and lift them high into the air, then drop them: they take fall damage." },
        // Universal
        { "Dash", "Key G. Dash toward a point as fast as a dodge, up to your dash distance. You can't act until you land. Transcend (hold G): dash further, much faster." },
        { "Block", "Raise your guard briefly (it costs strain, even past your max): extra block, and stuns that land last half as long. Getting hit while guarding lets you act again right away, but a heavy hit puts Block on cooldown. Follow-up: press Space to block again. Transcend (hold its key): full block (block-piercing hits still get through), stuns don't land, and heavy hits don't put it on cooldown." },
        // Enemies
        { "HeavyStrike", "Slow, heavy melee blow that stuns." },
        { "Sniper/RifleShot", "Basic ranged attack. Always available." },
        { "Sniper/Snipe", "Enter an aiming stance and snipe a target. Cancels if the target leaves line of sight." },
        { "Sniper/MarkingShot", "Fire a shot that marks the target (attacks hit it more easily) and become undetectable for a short time. Taking damage reveals you." },
        { "Assassin/Strike", "A basic melee strike." },
        { "Assassin/Polystep", "Blink to a point." },
        { "Assassin/HiddenStrike", "Become hidden while winding up, then dash to the target and deliver a strong strike." },
        { "Skirmisher/Strike", "A basic melee strike." },
        { "Skirmisher/FlowingDeath", "A melee attack. Each one used in a row winds up faster, down to a minimum." },
        { "Skirmisher/MentalCurrents", "Gain dodge and faster movement for a short while." },
        { "Healer/Repel", "Strike in a wide line in front, damaging enemies and pushing them away." },
        { "Caster/KineticBlast", "Basic ranged attack that knocks the target back a short way." },
        { "Caster/DistortSpace", "Distort space at a point: after a short windup it detonates, a heavy impact that damages and stuns everyone in a small circle." },
        { "Brutebeast/Ravage", "A slow, heavy melee blow that stuns. Opens Ravage Follow-up for a moment afterwards." },
        { "Brutebeast/RavageFollowup", "Right after Ravage only: another strike with more windup, recovery and damage." },
        { "Brutebeast/Charge", "After a windup, charge in a direction, dragging any enemy in the way along. Slam them into a wall for a heavy impact: big damage and a long stun." },
        { "Healer/DelugeOfCreation", "Charge: strain builds while you charge (any damage breaks it), then release it at an ally to heal them; the heal grows with charge time." },
        { "Wraith/Rend", "A basic melee attack." },
        { "Monarch/DivineJavelin", "Throws a javelin that deals damage and stuns." },
        { "Monarch/HordeOfMemories", "Flies into the air over the windup and summons Wraiths below, then drops back down." },
        { "Monarch/Incineration", "Flies up and toward its target over the windup until it is close enough, then fires a continuous beam that deals massive damage. Losing sight of the target interrupts it. Then flies back down." },
        { "Zola/WastefulThought", "Always on: nearby enemies gain strain over time." },
        { "Zola/Stomp", "Stomps the ground around it, damaging and stunning everyone nearby and flinging them into the air." },
        { "Zola/MentalOverload", "Unstoppable while it winds up, then emits a huge pulse that damages, stuns and strains every enemy in a wide area." },
        { "Howler/RavenousJaws", "Bite the target, dealing damage and stunning." },
        { "ConvergeRealities", "UNSTOPPABLE through a long windup (an Unravel still breaks it), then TEMPERANCE arrives sooner." },
        { "BrokenAscension", "UNSTOPPABLE through the windup. Then far faster, with shorter cooldowns and much more maximum health and strain, for the rest of the battle. Its killer is struck by the beam in turn, and TEMPERANCE comes sooner." },
        { "PurgeMinds", "A pulse over the whole map: every unit of the other side is stunned, longest close by and shortest far away." },
        { "Overwrite", "Channel on the nearest Obliterator in reach, raising its strain. At maximum it fights for your side until an enemy Unravels it." },
        { "Anamnesis", "Cast instead of dying: UNKILLABLE through the windup, then shielded, it channels, bringing in Wraiths beside it. It dies when the channel ends." },
        { "Howler/HowlingLament", "Only the pack's leader howls. Slows every enemy in a huge area and marks the target as FATED (its actions slowed), setting the pack on it." },
        { "Matriarch/Needlestorm", "Summons a swarm of barbs that shoot out in random directions, then home in on the closest enemy, gaining speed as they travel." },
        { "Matriarch/Carapace", "Gain a shield and bonus movement speed for a while, firing Needlestorm barbs meanwhile." },
        { "Matriarch/Captivate", "Stuns and interrupts the target, then channels, dragging it toward the Matriarch. If it arrives, it takes heavy damage and is stunned." },
        { "Deliverance/Disassociate", "A melee attack that afflicts the target with PERPLEXITY. It does nothing on its own, but lets Deliverance Slip behind them at once." },
        { "Deliverance/PraasHatred", "A fast, powerful melee attack that can be followed up again and again on the same target. After a few follow-ups, each one is a Heavy impact dealing far more damage." },
        { "Deliverance/Slip", "Teleport behind a PERPLEXED target instantly, from anywhere." },
        { "Deliverance/FestivalOfColors", "Gain action speed and move speed for a while, and access to Joyous Dance." },
        { "Deliverance/JoyousDance", "During Festival Of Colors: always dash away from enemies for the whole windup, keeping the target in range, then zap it with one of Marked, Time Slowed or Immobilized at random." },
        { "Deliverance/CloseTheLoop", "A powerful, wall-piercing ranged attack. If it is blocked or dodged, Deliverance teleports to the target and makes it FATED." },
        { "Deliverance/Stitch", "A melee attack that melds Deliverance into its target: untargetable and taking no damage, it heals and sheds strain while the target is lifted into the air, then dashes out of them." },
        { "Deliverance/Reduction", "Afflict every enemy in a line with REDUCTION: half movement speed, and strain building up over time." },
        { "Deliverance/SplitTheMinds", "At death's door: unkillable and unstoppable, Deliverance splits into its four parts. A pulse takes most of every other enemy's maximum health and pushes every unit far away." },
        { "Deliverance/ImprintUponItself", "Copy a random ability from a player unit's loadout into this unit's own, where it can be used normally. Each use makes it slower to wind up and recover, longer to cool down, and shorter in range." },
        { "Revl/Equipose", "Cast at maximum strain instead of being Unraveled: become UNSTOPPABLE and shed all strain over the windup, then release a giant wave of strife that damages enemies and heavily slows them." },
        { "Syne/Amahaltel", "A heavy ranged attack. Syne gains a lot of Dodge while winding it up." },
        { "Syne/Ripples", "An incredibly fast reaction shot." },
        { "Syne/ScryTheMeek", "Channel a killzone. Any enemy inside that uses an ability, Dash and Block included, is shot by Ripples." },
        { "Syne/WidenTheScope", "A piercing shot through walls that knocks back everyone in its line." },
        { "Exemplar/IntrepidAdvance", "Dash to a target, damaging and stunning it." },
        { "Exemplar/SparkTheFlame", "A melee attack. If it lands, even into a block, the Exemplar can follow up with Light the Pyre." },
        { "Exemplar/LightThePyre", "Follow-up to Spark the Flame: dash to the target and strike it with a strong slash, stunning it for a long time." },
        { "Exemplar/PiercingRetreat", "Dash away from the target while winding up a piercing strike that damages and stuns everything in a line." },
        { "Exemplar/SplitApartTheSky", "Blink up into the air to a random spot away from the target and call down a smite on the area around it. Hit the Exemplar while it hangs there to knock it down." },
        { "Primavaeran/AbstractDecay", "Creates a zone of decay that damages enemies inside over time and slows their movement." },
        { "Primavaeran/RecurrentRepel", "Pushes every enemy around it far away, damaging and stunning them." },
        { "Primavaeran/Distortion", "Teleports to a point, leaving behind a rift that damages enemies near where it stood and pulls them in." },
        { "Primavaeran/TearApartReality", "A long windup, then a channel over a huge area: delayed explosions go off across it, spread out. Starts the battle on cooldown." },
    };

    /// <summary>Gives an ability its look (ActionDefinition.Visuals) if it has none yet: an asset's own, once set (here or in
    /// the Inspector), is never overwritten. Abilities not listed keep Auto, and CombatVfx works a look out from them.</summary>
    /// <summary>The weakpoints an ability opens when it is first made (by ActionDefinition.Id): on its target, on its user
    /// while it winds up, on its user as it starts. Tune them on the asset afterwards.</summary>
    private static readonly Dictionary<string, int[]> WeakpointsById = new Dictionary<string, int[]>
    {
        { "mental_overload", new[] { 4, 4, 0 } },
        { "swift_engagement", new[] { 1, 0, 0 } },
        { "the_endless_hunt", new[] { 4, 0, 0 } },
        { "mark_of_the_unmaker", new[] { 1, 0, 0 } },
        { "extricate", new[] { 1, 0, 0 } },
        { "tracking_shot", new[] { 0, 0, 1 } },
        { "dreadful_fixation", new[] { 1, 0, 0 } },
        { "marking_shot", new[] { 1, 0, 0 } },
        { "sniper_marking_shot", new[] { 1, 0, 0 } },
        { "cataclysm", new[] { 0, 0, 4 } },
        { "true_inversion", new[] { 4, 0, 0 } },
        { "withering_end", new[] { 1, 0, 0 } },
        { "madness", new[] { 3, 0, 0 } },
        { "wrinkles_of_reality", new[] { 1, 0, 0 } },
        { "subjugate", new[] { 0, 2, 0 } },
        { "death_sentence", new[] { 4, 0, 0 } },
        { "cognitive_burden", new[] { 1, 0, 0 } },
        { "distort_space", new[] { 0, 1, 0 } },
        { "split_apart_the_sky", new[] { 0, 2, 0 } },
        { "charge", new[] { 0, 1, 0 } },
        { "hidden_strike", new[] { 1, 0, 0 } },
        { "divine_javelin", new[] { 1, 1, 0 } },
        { "disassociate", new[] { 1, 0, 0 } },
        { "close_the_loop", new[] { 4, 0, 0 } },
        { "joyous_dance", new[] { 1, 0, 0 } },
    };

    private static void ApplyWeakpoints(ActionDefinition a)
    {
        int[] w;
        if (a == null || !WeakpointsById.TryGetValue(a.Id ?? "", out w)) return;
        a.WeakpointsOnTarget = w[0]; a.WeakpointsOnSelfDuringWindup = w[1]; a.WeakpointsOnSelf = w[2];
    }

    public static void ApplyVisuals(ActionDefinition a)
    {
        ActionVisuals v;
        if (a == null || (a.Visuals != null && a.Visuals.IsSet) || !Visuals.TryGetValue(a.Id ?? "", out v)) return;
        a.Visuals = new ActionVisuals(v.Kind, v.Color, v.Width, v.Pierce);
        CombatTestSceneBuilder.MarkDirty(a);
    }

    // Per-ability looks (by ActionDefinition.Id): what each one's Visuals starts as.
    private static readonly Dictionary<string, ActionVisuals> Visuals = new Dictionary<string, ActionVisuals>
    {
        // Sharpshooter
        { "snipe", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.25f, 0.2f), 0.1f) },
        { "tracking_shot", new ActionVisuals(VfxKind.Tracer, new Color(0.5f, 0.95f, 1f), 0.13f, true) },
        { "snapshot", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.9f, 0.4f), 0.04f) },
        { "marking_shot", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.35f, 0.9f), 0.05f) },
        { "take_aim", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.3f, 0.25f)) },
        { "retaliate", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.6f, 0.2f)) },
        { "trap", new ActionVisuals(VfxKind.Lob, new Color(0.4f, 0.85f, 1f)) },
        { "rifle_shot", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.95f, 0.7f), 0.035f) },
        // Melee Fighter
        { "slash", new ActionVisuals(VfxKind.Slash, new Color(0.95f, 0.95f, 1f), 0.1f) },
        { "rapid_slices", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.9f, 0.35f), 0.06f) },
        { "steady_strikes", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.7f, 0.35f), 0.14f) },
        { "evasive_strike", new ActionVisuals(VfxKind.Slash, new Color(0.4f, 1f, 0.95f), 0.1f) },
        { "battle_trance", new ActionVisuals(VfxKind.Buff, new Color(0.75f, 0.35f, 1f)) },
        { "final_cut", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.1f, 0.2f), 0.28f) },
        { "wrath", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.2f, 0.15f)) },
        { "fatebreak", new ActionVisuals(VfxKind.Slash, new Color(0.75f, 0.1f, 0.45f), 0.36f) },
        // Tank
        { "mace_strike", new ActionVisuals(VfxKind.Slash, new Color(0.9f, 0.8f, 0.5f), 0.16f) },
        { "shield_slam", new ActionVisuals(VfxKind.Shockwave, new Color(0.55f, 0.75f, 1f), 0.12f) },
        { "chain_hook", new ActionVisuals(VfxKind.Chain, new Color(0.75f, 0.75f, 0.8f), 0.06f) },
        { "shockwave", new ActionVisuals(VfxKind.Shockwave, new Color(0.95f, 0.8f, 0.55f), 0.16f) },
        { "brace", new ActionVisuals(VfxKind.Buff, new Color(0.4f, 0.65f, 1f)) },
        { "phantom_strike", new ActionVisuals(VfxKind.Slash, new Color(0.55f, 0.9f, 1f), 0.14f) },
        { "mesmerize", new ActionVisuals(VfxKind.Buff, new Color(0.85f, 0.5f, 1f)) },
        { "mesmer_strike", new ActionVisuals(VfxKind.Slash, new Color(0.85f, 0.5f, 1f), 0.07f) },
        { "bash", new ActionVisuals(VfxKind.Beam, new Color(0.9f, 0.75f, 0.45f), 0.3f) },
        { "subjugate", new ActionVisuals(VfxKind.Slash, new Color(0.85f, 0.6f, 0.35f), 0.2f) },
        { "subjugate_headbutt", new ActionVisuals(VfxKind.Slash, new Color(0.95f, 0.8f, 0.55f), 0.08f) },
        { "torrent_of_strife", new ActionVisuals(VfxKind.Beam, new Color(0.85f, 0.25f, 0.5f), 0.3f) },
        { "stutter", new ActionVisuals(VfxKind.Bolt, new Color(0.95f, 0.95f, 1f), 0.04f) },
        { "lance_of_destiny", new ActionVisuals(VfxKind.Beam, new Color(1f, 0.85f, 0.35f), 0.25f) },
        // Universal
        { "block", new ActionVisuals(VfxKind.Buff, new Color(0.55f, 0.85f, 1f)) },
        // Paradigm User
        { "spark", new ActionVisuals(VfxKind.Bolt, new Color(0.45f, 0.9f, 1f), 0.05f) },
        { "reconstruct", new ActionVisuals(VfxKind.Heal, new Color(0.35f, 1f, 0.5f)) },
        { "rift_line", new ActionVisuals(VfxKind.Beam, new Color(0.7f, 0.35f, 1f), 0.2f) },
        { "cataclysm", new ActionVisuals(VfxKind.Shockwave, new Color(0.65f, 0.3f, 1f), 0.25f) },
        { "second_mind", new ActionVisuals(VfxKind.Bolt, new Color(0.45f, 1f, 1f), 0.05f) },
        { "wrinkles_of_reality", new ActionVisuals(VfxKind.Bolt, new Color(0.75f, 0.45f, 1f), 0.05f) },
        { "amblivate", new ActionVisuals(VfxKind.Bolt, new Color(0.95f, 0.9f, 1f), 0.06f) },
        { "withering_end", new ActionVisuals(VfxKind.Beam, new Color(0.55f, 0.75f, 0.3f), 0.12f) },
        { "madness", new ActionVisuals(VfxKind.Bolt, new Color(1f, 0.25f, 0.35f), 0.06f) },
        { "wild_swing", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.8f, 0.6f), 0.09f) },
        { "termouls_monolith", new ActionVisuals(VfxKind.Buff, new Color(0.55f, 0.8f, 1f), 0.06f) },
        { "karraerms_hedron", new ActionVisuals(VfxKind.Buff, new Color(0.75f, 0.55f, 1f), 0.06f) },
        { "crash_down", new ActionVisuals(VfxKind.Shockwave, new Color(0.55f, 0.8f, 1f), 0.16f) },
        { "massacre", new ActionVisuals(VfxKind.Slash, new Color(0.75f, 0.55f, 1f), 0.14f) },
        { "omen", new ActionVisuals(VfxKind.Shockwave, new Color(0.75f, 0.55f, 1f), 0.12f) },
        { "monge_amperes_perfection", new ActionVisuals(VfxKind.Buff, new Color(0.6f, 0.95f, 1f), 0.06f) },
        { "beckon", new ActionVisuals(VfxKind.Bolt, new Color(0.75f, 0.85f, 1f), 0.05f) },
        { "schalys_convextion", new ActionVisuals(VfxKind.Buff, new Color(0.85f, 0.5f, 0.95f), 0.06f) },
        { "outburst", new ActionVisuals(VfxKind.Shockwave, new Color(0.85f, 0.5f, 0.95f), 0.12f) },
        { "dereliction", new ActionVisuals(VfxKind.Buff, new Color(0.85f, 0.5f, 0.95f), 0.06f) },
        { "opening_theorem", new ActionVisuals(VfxKind.Slash, new Color(0.95f, 0.9f, 0.6f), 0.14f) },
        { "conjecture", new ActionVisuals(VfxKind.Slash, new Color(0.95f, 0.9f, 0.6f), 0.1f) },
        { "monostep", new ActionVisuals(VfxKind.Buff, new Color(0.9f, 0.95f, 1f), 0.06f) },
        { "impending_demise", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.8f, 0.2f), 0.1f) },
        { "a_duet", new ActionVisuals(VfxKind.Slash, new Color(0.9f, 0.95f, 1f), 0.12f) },
        { "clear_and_steady", new ActionVisuals(VfxKind.Buff, new Color(0.6f, 0.9f, 1f), 0.06f) },
        { "scepter_of_tyranny", new ActionVisuals(VfxKind.Bolt, new Color(0.6f, 0.45f, 1f), 0.06f) },
        { "scepter_of_neglect", new ActionVisuals(VfxKind.Bolt, new Color(0.6f, 0.45f, 1f), 0.06f) },
        { "scepter_of_insanity", new ActionVisuals(VfxKind.Bolt, new Color(0.6f, 0.45f, 1f), 0.06f) },
        { "spatial_chrysalis", new ActionVisuals(VfxKind.Buff, new Color(0.6f, 0.45f, 1f), 0.06f) },
        { "cross_beyond_thresholds", new ActionVisuals(VfxKind.Buff, new Color(0.6f, 0.8f, 1f), 0.06f) },
        { "stride_in_unison", new ActionVisuals(VfxKind.Buff, new Color(0.6f, 0.8f, 1f), 0.06f) },
        { "counterpoise", new ActionVisuals(VfxKind.Buff, new Color(0.55f, 0.85f, 1f), 0.06f) },
        { "grasp_and_impel", new ActionVisuals(VfxKind.Bolt, new Color(0.9f, 0.85f, 0.6f), 0.05f) },
        { "fissure", new ActionVisuals(VfxKind.Shockwave, new Color(0.7f, 0.55f, 0.35f), 0.12f) },
        { "delayed_crush", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.45f, 0.35f), 0.08f) },
        { "rupture", new ActionVisuals(VfxKind.Shockwave, new Color(1f, 0.45f, 0.35f), 0.1f) },
        { "impel", new ActionVisuals(VfxKind.Shockwave, new Color(0.9f, 0.85f, 0.6f), 0.1f) },
        { "gift_of_thought", new ActionVisuals(VfxKind.Bolt, new Color(1f, 0.85f, 0.45f), 0.05f) },
        { "supersede", new ActionVisuals(VfxKind.Bolt, new Color(0.75f, 0.6f, 1f), 0.06f) },
        { "pressure_points", new ActionVisuals(VfxKind.Bolt, new Color(1f, 0.8f, 0.2f), 0.07f) },
        { "finite_blade", new ActionVisuals(VfxKind.Slash, new Color(0.9f, 0.95f, 1f), 0.09f) },
        { "incoherency", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.5f, 0.8f), 0.09f) },
        { "gouge", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.8f, 0.2f), 0.12f) },
        { "recursive_severance", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.35f, 0.3f), 0.11f) },
        { "graze_the_precipice", new ActionVisuals(VfxKind.Buff, new Color(0.9f, 0.95f, 1f), 0.06f) },
        { "unsigned_rebuttal", new ActionVisuals(VfxKind.Buff, new Color(0.9f, 0.95f, 1f), 0.06f) },
        { "summation", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.8f, 0.2f), 0.1f) },
        { "vindication", new ActionVisuals(VfxKind.Buff, new Color(0.95f, 0.25f, 0.2f), 0.06f) },
        { "quell_the_uproar", new ActionVisuals(VfxKind.Shockwave, new Color(0.45f, 0.55f, 0.9f), 0.15f) },
        { "mindmeld", new ActionVisuals(VfxKind.Bolt, new Color(0.6f, 1f, 0.85f), 0.05f) },
        { "theory_of_displacement", new ActionVisuals(VfxKind.Bolt, new Color(0.75f, 0.6f, 1f), 0.06f) },
        { "splinters", new ActionVisuals(VfxKind.Bolt, new Color(0.85f, 0.75f, 1f), 0.035f) },
        { "baneful_domain", new ActionVisuals(VfxKind.Shockwave, new Color(0.6f, 0.15f, 0.3f), 0.2f) },
        { "mindshatter", new ActionVisuals(VfxKind.Bolt, new Color(1f, 0.35f, 0.85f), 0.12f) },
        // Sharpshooter, round AF
        { "dreadful_fixation", new ActionVisuals(VfxKind.Beam, new Color(0.45f, 0.1f, 0.2f), 0.05f) },
        { "crippling_pursuit", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.55f, 0.2f)) },
        { "mental_weapon", new ActionVisuals(VfxKind.Tracer, new Color(0.55f, 0.95f, 1f), 0.06f) },
        // Enemy types
        { "sniper_snipe", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.25f, 0.2f), 0.1f) },
        { "sniper_marking_shot", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.35f, 0.9f), 0.05f) },
        { "sniper_rifle_shot", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.95f, 0.7f), 0.035f) },
        { "assassin_strike", new ActionVisuals(VfxKind.Slash, new Color(0.7f, 0.6f, 1f), 0.09f) },
        { "hidden_strike", new ActionVisuals(VfxKind.Slash, new Color(0.45f, 0.3f, 0.9f), 0.18f) },
        { "polystep", new ActionVisuals(VfxKind.Buff, new Color(0.6f, 0.5f, 1f)) },
        { "skirmisher_strike", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.8f, 0.6f), 0.09f) },
        { "flowing_death", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.45f, 0.35f), 0.07f) },
        { "mental_currents", new ActionVisuals(VfxKind.Buff, new Color(0.45f, 0.95f, 0.85f)) },
        { "repel", new ActionVisuals(VfxKind.Beam, new Color(0.6f, 1f, 0.75f), 0.3f) },
        { "deluge_of_creation", new ActionVisuals(VfxKind.Heal, new Color(0.35f, 1f, 0.6f)) },
        { "kinetic_blast", new ActionVisuals(VfxKind.Bolt, new Color(0.6f, 0.85f, 1f), 0.06f) },
        { "distort_space", new ActionVisuals(VfxKind.Shockwave, new Color(0.55f, 0.3f, 1f), 0.18f) },
        { "ravage", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.55f, 0.2f), 0.18f) },
        { "ravage_followup", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.3f, 0.15f), 0.26f) },
        { "charge", new ActionVisuals(VfxKind.Beam, new Color(0.85f, 0.55f, 0.3f), 0.35f) },
        // Round 12
        { "skyward_demise", new ActionVisuals(VfxKind.Buff, new Color(0.6f, 0.9f, 1f)) },
        { "flickershots", new ActionVisuals(VfxKind.Tracer, new Color(0.7f, 1f, 0.95f), 0.03f) },
        { "etching_of_voracity", new ActionVisuals(VfxKind.Buff, new Color(0.85f, 0.1f, 0.2f)) },
        { "praas_truth", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.85f, 0.35f), 0.3f) },
        { "behemoths_arrival", new ActionVisuals(VfxKind.Shockwave, new Color(0.9f, 0.7f, 0.4f), 0.25f) },
        // Enemies
        { "heavy_strike", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.55f, 0.2f), 0.18f) },
        // Round 13
        { "lethal_prescience", new ActionVisuals(VfxKind.Slash, new Color(0.85f, 0.9f, 1f), 0.2f) },
        { "swift_engagement", new ActionVisuals(VfxKind.Slash, new Color(0.6f, 1f, 0.9f), 0.05f) },
        { "sanctity", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.88f, 0.45f)) },
        { "heretics_ascent", new ActionVisuals(VfxKind.Slash, new Color(0.85f, 0.45f, 0.3f), 0.22f) },
        { "chronosphere", new ActionVisuals(VfxKind.Buff, new Color(0.5f, 0.6f, 1f)) },
        // Round O
        { "cognitive_burden", new ActionVisuals(VfxKind.Bolt, new Color(0.85f, 0.55f, 1f), 0.06f) },
        { "banishment", new ActionVisuals(VfxKind.Shockwave, new Color(1f, 0.85f, 0.5f), 0.2f) },
        { "death_sentence", new ActionVisuals(VfxKind.Chain, new Color(0.6f, 0.2f, 0.85f), 0.08f) },
        { "a_million_cuts", new ActionVisuals(VfxKind.Slash, new Color(0.9f, 0.95f, 1f), 0.05f) },
        { "fighter_polystep", new ActionVisuals(VfxKind.Buff, new Color(0.6f, 0.5f, 1f)) },
        { "the_endless_hunt", new ActionVisuals(VfxKind.Bolt, new Color(0.55f, 0.15f, 0.35f), 0.05f) },
        { "you", new ActionVisuals(VfxKind.Chain, new Color(0.78f, 0.8f, 0.86f), 0.07f) },
        { "savior", new ActionVisuals(VfxKind.Shockwave, new Color(0.95f, 0.85f, 0.55f), 0.2f) },
        { "regeneration_seal", new ActionVisuals(VfxKind.Heal, new Color(0.45f, 1f, 0.5f)) },
        { "true_inversion", new ActionVisuals(VfxKind.Bolt, new Color(0.4f, 1f, 0.85f), 0.05f) },
        { "unmake_the_harm", new ActionVisuals(VfxKind.Heal, new Color(0.5f, 1f, 0.65f), 0.1f) },
        { "recollections_of_self", new ActionVisuals(VfxKind.Buff, new Color(0.65f, 0.55f, 0.95f), 0.1f) },
        { "soulseeker", new ActionVisuals(VfxKind.Tracer, new Color(0.55f, 0.95f, 1f), 0.08f) },
        { "refraction_cloak", new ActionVisuals(VfxKind.Buff, new Color(0.7f, 0.9f, 1f), 0.1f) },
        { "destiny_closes_in", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.85f, 0.45f), 0.07f) },
        { "fate_encumbers_its_prey", new ActionVisuals(VfxKind.Tracer, new Color(0.85f, 0.55f, 1f), 0.08f) },
        { "witness_to_the_end", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.35f, 0.3f), 0.13f) },
        { "trammels", new ActionVisuals(VfxKind.Shockwave, new Color(0.55f, 0.85f, 0.4f), 0.1f) },
        { "minutes_turn_to_centuries", new ActionVisuals(VfxKind.Heal, new Color(0.55f, 0.6f, 1f)) },
        { "flurry", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.85f, 0.3f)) },
        { "disassociate", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.3f, 0.85f), 0.1f) },
        { "praas_hatred", new ActionVisuals(VfxKind.Slash, new Color(0.85f, 0.1f, 0.25f), 0.12f) },
        { "slip", new ActionVisuals(VfxKind.Buff, new Color(0.3f, 1f, 0.9f)) },
        { "festival_of_colors", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.6f, 0.9f), 0.12f) },
        { "joyous_dance", new ActionVisuals(VfxKind.Bolt, new Color(1f, 0.75f, 0.35f), 0.06f) },
        { "close_the_loop", new ActionVisuals(VfxKind.Beam, new Color(1f, 0.85f, 0.4f), 0.14f) },
        { "stitch", new ActionVisuals(VfxKind.Slash, new Color(0.3f, 1f, 0.9f), 0.1f) },
        { "reduction_line", new ActionVisuals(VfxKind.Shockwave, new Color(0.55f, 0.75f, 0.3f), 0.2f) },
        { "split_the_minds", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.3f, 0.85f), 0.25f) },
        { "imprint_upon_itself", new ActionVisuals(VfxKind.Bolt, new Color(1f, 0.3f, 0.85f), 0.05f) },
        { "equipose", new ActionVisuals(VfxKind.Shockwave, new Color(0.55f, 1f, 0.45f), 0.3f) },
        { "amahaltel", new ActionVisuals(VfxKind.Tracer, new Color(0.7f, 0.85f, 1f), 0.12f) },
        { "ripples", new ActionVisuals(VfxKind.Tracer, new Color(0.55f, 0.9f, 1f), 0.05f) },
        { "scry_the_meek", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.3f, 0.3f), 0.15f) },
        { "widen_the_scope", new ActionVisuals(VfxKind.Shockwave, new Color(0.7f, 0.85f, 1f), 0.22f) },
        { "intrepid_advance", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.85f, 0.4f), 0.12f) },
        { "spark_the_flame", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.7f, 0.3f), 0.1f) },
        { "light_the_pyre", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.45f, 0.15f), 0.24f) },
        { "piercing_retreat", new ActionVisuals(VfxKind.Beam, new Color(1f, 0.9f, 0.55f), 0.2f, true) },
        { "split_apart_the_sky", new ActionVisuals(VfxKind.Shockwave, new Color(1f, 0.88f, 0.45f), 0.1f) },
        { "rend", new ActionVisuals(VfxKind.Slash, new Color(0.55f, 0.45f, 0.85f), 0.1f) },
        { "divine_javelin", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.92f, 0.55f), 0.09f) },
        { "horde_of_memories", new ActionVisuals(VfxKind.Buff, new Color(0.55f, 0.45f, 0.85f)) },
        { "incineration", new ActionVisuals(VfxKind.Beam, new Color(1f, 0.6f, 0.2f), 0.35f) },
        { "wasteful_thought", new ActionVisuals(VfxKind.Buff, new Color(0.45f, 0.75f, 1f)) },
        { "ravenous_jaws", new ActionVisuals(VfxKind.Slash, new Color(0.95f, 0.55f, 0.35f), 0.12f) },
        { "howling_lament", new ActionVisuals(VfxKind.Shockwave, new Color(0.6f, 0.65f, 1f), 0.1f) },
        { "needlestorm", new ActionVisuals(VfxKind.Buff, new Color(0.85f, 0.5f, 1f)) },
        { "vipers", new ActionVisuals(VfxKind.Buff, new Color(0.55f, 1f, 0.6f)) },
        { "divulge", new ActionVisuals(VfxKind.Bolt, new Color(0.8f, 0.85f, 1f), 0.06f) { Orb = true } },
        { "devour", new ActionVisuals(VfxKind.Slash, new Color(0.35f, 0.1f, 0.4f), 0.14f) },
        { "overcompute", new ActionVisuals(VfxKind.Buff, new Color(0.7f, 0.8f, 1f)) },
        { "repress", new ActionVisuals(VfxKind.Shockwave, new Color(0.4f, 0.15f, 0.5f), 0.14f) },
        { "measurement", new ActionVisuals(VfxKind.Bolt, new Color(0.6f, 0.7f, 1f), 0.04f) },
        { "unleash", new ActionVisuals(VfxKind.Shockwave, new Color(0.55f, 0.2f, 0.65f), 0.14f) },
        { "fray_the_mind", new ActionVisuals(VfxKind.Bolt, new Color(0.85f, 0.7f, 1f), 0.08f) { Orb = true } },
        { "rampage", new ActionVisuals(VfxKind.Slash, new Color(0.3f, 0.08f, 0.35f), 0.18f) },
        { "neurosis", new ActionVisuals(VfxKind.Buff, new Color(0.3f, 0.05f, 0.35f), 0.08f) },
        { "regression", new ActionVisuals(VfxKind.Buff, new Color(0.7f, 0.75f, 0.9f), 0.06f) },
        { "shattered_mind", new ActionVisuals(VfxKind.Buff, new Color(0.85f, 0.15f, 0.25f), 0.08f) },
        { "feint", new ActionVisuals(VfxKind.Slash, new Color(0.85f, 0.9f, 1f), 0.05f) },
        { "third_intention", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.8f, 0.45f), 0.06f) },
        { "breakthrough", new ActionVisuals(VfxKind.Slash, new Color(1f, 0.55f, 0.35f), 0.12f) },
        { "contempt", new ActionVisuals(VfxKind.Slash, new Color(0.7f, 0.5f, 1f), 0.08f) },
        { "countersign", new ActionVisuals(VfxKind.Bolt, new Color(1f, 0.85f, 0.4f), 0.05f) },
        { "wrathful_reflection", new ActionVisuals(VfxKind.Buff, new Color(1f, 0.45f, 0.3f), 0.06f) },
        { "compositions_of_destruction", new ActionVisuals(VfxKind.Shockwave, new Color(1f, 0.5f, 0.85f), 0.1f) },
        { "strange_axis", new ActionVisuals(VfxKind.Shockwave, new Color(0.75f, 0.55f, 1f), 0.08f) },
        { "obstruction", new ActionVisuals(VfxKind.Buff, new Color(0.6f, 0.65f, 0.8f), 0.06f) },
        { "carapace", new ActionVisuals(VfxKind.Buff, new Color(0.55f, 0.95f, 0.9f)) },
        { "captivate", new ActionVisuals(VfxKind.Beam, new Color(0.95f, 0.45f, 0.95f), 0.08f) },
        { "stomp", new ActionVisuals(VfxKind.Shockwave, new Color(0.45f, 0.75f, 1f), 0.2f) },
        { "mental_overload", new ActionVisuals(VfxKind.Shockwave, new Color(0.55f, 0.85f, 1f), 0.3f) },
        { "abstract_decay", new ActionVisuals(VfxKind.Lob, new Color(0.55f, 0.2f, 0.45f)) },
        { "recurrent_repel", new ActionVisuals(VfxKind.Shockwave, new Color(0.75f, 0.3f, 0.6f), 0.2f) },
        { "distortion", new ActionVisuals(VfxKind.Buff, new Color(0.65f, 0.25f, 0.75f)) },
        { "tear_apart_reality", new ActionVisuals(VfxKind.Buff, new Color(0.85f, 0.2f, 0.45f)) },
        { "pierce_the_wound", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.4f, 0.35f), 0.04f) },
        { "extricate", new ActionVisuals(VfxKind.Tracer, new Color(1f, 0.75f, 0.4f), 0.12f) },
        { "mark_of_the_unmaker", new ActionVisuals(VfxKind.Tracer, new Color(0.75f, 0.2f, 0.9f), 0.05f) },
    };

    // Earlier default texts, replaced by the current ones where an asset still has one of them unedited. When a
    // description above changes, add the text it had here.
    private static readonly Dictionary<string, string[]> OldDescriptions = new Dictionary<string, string[]>
    {
        { "Primavaeran/AbstractDecay", new[] { "Creates a zone of decay for 4 seconds that damages enemies inside every second and halves their movement speed." } },
        { "Syne/ScryTheMeek", new[] { "Channel a 15m killzone for 5 seconds. Any enemy inside that uses an ability, Dash and Block included, is shot by Ripples." } },
        { "Syne/Amahaltel", new[] { "A heavy ranged attack. Syne gains 75% Dodge while winding it up." } },
        { "Revl/Equipose", new[] { "Cast at maximum strain instead of being Unraveled: become UNSTOPPABLE and shed all strain over the windup, then release a giant wave of strife that damages enemies and slows them by 75%." } },
        { "Deliverance/ImprintUponItself", new[] { "Copy a random ability from a player unit's loadout into this unit's own, where it can be used normally. Each use adds 0.1s to its windup and recovery, 0.25s to its cooldown, and takes 2m off its range." } },
        { "Deliverance/SplitTheMinds", new[] { "At death's door: unkillable and unstoppable, Deliverance splits into its four parts. A pulse takes 75% of every other enemy's maximum health and pushes every unit 9m away." } },
        { "Deliverance/FestivalOfColors", new[] { "Gain 50% action speed and move speed for 4 seconds, and access to Joyous Dance." } },
        { "Deliverance/PraasHatred", new[] { "A fast, powerful melee attack that can be followed up again and again on the same target. After the 2nd follow-up, each one is a Heavy impact dealing double damage." } },
        { "Matriarch/Captivate", new[] { "Stuns and interrupts the target, then channels for up to 3 seconds, dragging it toward the Matriarch. If it arrives, it takes heavy damage and is stunned." } },
        { "Matriarch/Carapace", new[] { "Gain a shield and bonus movement speed for 3 seconds, firing a Needlestorm barb every 0.4 seconds meanwhile." } },
        { "Matriarch/Needlestorm", new[] { "Summons a swarm of 10 barbs that shoot out in random directions, then home in on the closest enemy, gaining speed as they travel." } },
        { "Howler/HowlingLament", new[] { "Only the pack's leader howls. Slows every enemy within 30m and marks the target as FATED (its actions slowed), setting the pack on it." } },
        { "ConvergeRealities", new[] { "UNSTOPPABLE through a long windup (an Unravel still breaks it), then TEMPERANCE arrives 5 seconds sooner." } },
        { "Zola/MentalOverload", new[] { "Unstoppable while it winds up, then emits a huge pulse that damages, stuns and strains every enemy within 15m." } },
        { "Zola/Stomp", new[] { "Stomps the ground around it, damaging and stunning everyone within 7m and flinging them into the air." } },
        { "Zola/WastefulThought", new[] { "Always on: enemies within 7m gain 5 strain every second." } },
        { "Monarch/HordeOfMemories", new[] { "Flies into the air over the windup and summons 4 Wraiths below over 1 second, then drops back down." } },
        { "Healer/DelugeOfCreation", new[] { "Charge: strain builds while you charge (any damage breaks it), then release it at an ally to heal them; up to 3x the heal at full charge." } },
        { "Brutebeast/RavageFollowup", new[] { "Right after Ravage only: another strike with 50% more windup, recovery and damage." } },
        { "Skirmisher/MentalCurrents", new[] { "Gain +50% dodge and faster movement for 2 seconds." } },
        { "Skirmisher/FlowingDeath", new[] { "A melee attack. Each one used in a row winds up 0.1s faster, down to 0.1s." } },
        { "Amblivate", new[] { "Stun an enemy for 1.5s and lift them 7m into the air, then drop them: they take fall damage." } },
        { "WrinklesOfReality", new[] { "Pick an ally, an enemy or yourself, then a point within 10m of them: they teleport there. No hit roll." } },
        { "SecondMind", new[] { "Speed up an ally's actions by 1.5x, or slow an enemy's by 1.5x, for 3 seconds. No hit roll." } },
        { "Chronosphere", new[] { "Channel: a sphere around you that halves enemies' action speed for up to 2.5 seconds. You can't act or cancel it while channeling, and any damage or stun breaks it." } },
        { "LanceOfDestiny", new[] { "Charge: start charging (strain builds while you do; any damage breaks it), then aim and release. The lance hits the first enemy in its path; damage and stun grow with charge time, up to 4x damage and 6x stun." } },
        { "RiftLine", new[] { "Deal damage in a line that pierces terrain and 25% block." } },
        { "Mindshatter", new[] { "Deal heavy damage to a target. Transcend (hold its key, +40 strain): +1% damage for each point of strain on the target and on you, and you UNRAVEL right after." } },
        { "BanefulDomain", new[] { "Create a zone that damages enemies inside, more the longer it stays up. Casting this again while the zone is up renews it, for 15 strain." } },
        { "Splinters", new[] { "Lodge a splinter in reality in an enemy: a stack of SPLINTER. When they become UNRAVELED, each SPLINTER deals 15 extra damage and stuns them 0.2 seconds longer." } },
        { "Summation", new[] { "Dash up to 6m to an enemy, open 4 weakpoints on them for 3 seconds, and make them FATED (far slower actions) for as long." } },
        { "TheoryOfDisplacement", new[] { "Pick two units in range: they are displaced up to 6m toward each other. Transcend (+5 strain) to displace them 6m away from each other instead." } },
        { "QuellTheUproar", new[] { "Enemies within 6m are heavily slowed (75% slower movement for 3 seconds) and pushed 7m away. Your NEMESIS is slowed but not pushed." } },
        { "Vindication", new[] { "Gain HASTE for a moment (100% faster actions for 0.75 seconds). If your NEMESIS is within 11m, instantly teleport to its far side." } },
        { "UnsignedRebuttal", new[] { "The Duelist's Block. After the windup, parry for 0.25 seconds: no damage, no stun. Parrying a hit sheds 15 strain, skips the recovery, and opens a follow-up: another parry with no windup. No cooldown; Transcended, no windup but a 4 second cooldown." } },
        { "GrazeThePrecipice", new[] { "Dash up to 7m. Every other ability comes off cooldown, and 4 weakpoints open on you." } },
        { "RecursiveSeverance", new[] { "A brutal slash, linked to itself: use it again and again in a row, on any target, and each one deals 25% more damage and costs 25% more strain than the first." } },
        { "Gouge", new[] { "Dash 5m in a line, hitting every enemy in the way and breaking 1 of their weakpoints, from any side." } },
        { "Incoherency", new[] { "A quick melee strike that stuns, strains, and opens 1 weakpoint." } },
        { "FiniteBlade", new[] { "A melee slash that opens 1 weakpoint on its target." } },
        { "PressurePoints", new[] { "Break up to 2 of an enemy's weakpoints, from any side. An enemy with none is pushed 6m away instead." } },
        { "Supersede", new[] { "Swap the places of two units: pick one, then the other, both within range. Swapped enemies gain 1 weakpoint; swapped allies act 50% faster for 1.5 seconds." } },
        { "GiftOfThought", new[] { "Channel your mind into an ally for up to 2.5 seconds: while it lasts, they are HASTED, acting 50% faster. Any damage on you breaks the channel." } },
        { "GraspAndImpel", new[] { "Pull an ally to you and hold them for up to 2 seconds: they can't act, and you can only move or throw them. Thrown, they gain a 30 health shield and fly out up to 18m, stopping at the first enemy they strike, dealing heavy damage and stunning them." } },
        { "Counterpoise", new[] { "Inscribe an area on the ground: for 1.5 seconds, every ally within it has 100% Block." } },
        { "StrideInUnison", new[] { "Blink to a point, taking every ally within 5m with you, each keeping its place relative to you. Transcend: enemies within 5m come too." } },
        { "CrossBeyondThresholds", new[] { "Blink up to 27m and mark where you stood. Gain 50% action speed for 4 seconds; taking damage or dashing in that time sends you back to the mark." } },
        { "SpatialChrysalis", new[] { "Apply VOIDED to an ally or enemy and channel for up to 3 seconds: they can do nothing and nothing can touch them. When the channel ends or is broken, they return and are stunned." } },
        { "ScepterOfTyranny", new[] { "Blink an ally or enemy to a point near where they stand. Follow up quickly for the next effect instead: first, as Scepter of Neglect, faster actions and weakpoints; then, as Scepter of Insanity, MADNESS, after which the ability goes on cooldown. Focusing starts it over.", "Blink an ally or enemy to a point within 5m of where they stand. Follow up within 1.5 seconds for the next effect instead: first, as Scepter of Neglect, 50% faster actions for 1.5 seconds and 2 weakpoints; then, as Scepter of Insanity, MADNESS for 2 seconds, after which the ability is on cooldown for 2 seconds. Focusing starts it over." } },
        { "ShatterTheFoundations", new[] { "Perform a strong melee attack and gain 3 HYSTERIA. Transcend to deal more damage and gain 6 HYSTERIA." } },
        { "Feast", new[] { "Take a massive bite out of an enemy, dealing more damage the more health they are missing. If you kill them, you heal and gain 5 HYSTERIA." } },
        { "MadnessSpillsForth", new[] { "Gain 5 HYSTERIA during the windup, then dash at the nearest target, ally or enemy, and strike them three times with your basic attack at increased action speed, chasing them as you go." } },
        { "Withdrawal", new[] { "Channel, exposing 4 weakpoints on yourself while you do, and shed strain." } },
        { "BlindRampage", new[] { "Dash in a direction, damaging enemies and allies hit. Gain 1 HYSTERIA per unit hit." } },
        { "HowlingEnd", new[] { "Charge up a blast, increasing its range, damage, knockback and stun by up to 200%. Release it to damage enemies in a line and knock them back." } },
        { "Rampage", new[] { "Dash in a direction, damaging every enemy in your path. Each enemy struck gives 1 HYSTERIA." } },
        { "Measurement", new[] { "MARK an enemy and slow their movement by 75%." } },
        { "Devour", new[] { "Rip into the target, dealing damage. Gives 1 HYSTERIA." } },
        { "StrangeAxis", new[] { "Inscribe an area into a new axis of reality: damage anyone inside takes costs no health, but 75% of it is added as strain." } },
        { "WrathfulReflection", new[] { "Shield an ally or yourself. While the shield holds, half of the damage and stun they take is reflected back at the attacker after 0.25 seconds." } },
        { "ThirdIntention", new[] { "Gain INTENTION: your next two abilities within 2 seconds have no recovery." } },
        { "Feint", new[] { "Feint at a target, making them Block. If they can't act or can't Block when it lands, they gain 25 strain instead." } },
        { "ClearAndSteady", new[] { "Steady yourself: the next ability you use within 4 seconds has no windup." } },
        { "Conjecture", new[] { "Follow-up to Opening Theorem: dash 9m through enemies, walls and cover, making each enemy in the way FATED for 1 second and slashing them once every 0.2 seconds for each weakpoint they have. Each slash breaks a weakpoint." } },
        { "OpeningTheorem", new[] { "Dash up to 6m to an enemy, straight through walls and cover, strike them, then bound into the air past them. Follow up with Conjecture within 1.5 seconds." } },
        { "ImpendingDemise", new[] { "A quick melee strike that makes the target FATED (far slower actions) for 2 seconds and reveals 2 weakpoints." } },
        { "Hedron/Omen", new[] { "The Hedron rises, then blinks to the target point, pulling enemies within 7m toward it and stunning them." } },
        { "Hedron/Massacre", new[] { "The Hedron charges 8m in a direction, damaging enemies it hits and dragging them along." } },
        { "Stellation/Outburst", new[] { "The Stellation dashes up to 8m to a point and bursts, IMMOBILIZING enemies within 6m for 0.75 seconds." } },
        { "Stellation/Dereliction", new[] { "Always on: enemies within 6m of The Stellation take 10 damage a second and move 30% slower." } },
        { "Infinite/Beckon", new[] { "Target an enemy: the next time it can act, it is forced to walk toward The Infinite for 1.5 seconds." } },
        { "Infinite/ImperfectApotheosis", new[] { "Always on: an enemy that touches The Infinite is violently pulled into it and VOIDED for 1 second, then tossed 4m out in a random direction, taking 24 heavy damage and stunned for 1 second." } },
        { "SchalysConvextion", new[] { "Summon a Makina, The Stellation, at the target point, which at once bursts there, IMMOBILIZING enemies within 6m. Enemies near it take damage over time and move slower. Targeted abilities used on a Makina go on half their cooldown." } },
        { "Madness", new[] { "Afflict an enemy or an ally with MADNESS for 3 seconds: 50% more damage, 75% faster actions and 50% faster movement, but they can only use their basic attack, again and again, on the nearest enemy. Without a basic attack, they gain Wild Swing, a weak, inaccurate melee attack, for as long as it lasts." } },
        { "WitheringEnd", new[] { "Channel cognitive decay on a target for up to 2.5 seconds while they stay in your sight, dealing damage over time and slowing their movement. If the channel runs its course, a final heavy burst damages and stuns them. Damage on you breaks the channel." } },
        { "MentalWeapon", new[] { "Fire a shot at an ally, storing a bullet in their mind: MENTAL WEAPON for 3 seconds. If they deal single-target damage in that time, the bullet fires out 0.5 seconds later, dealing heavy damage to their target and stunning." } },
        { "CripplingPursuit", new[] { "Dash to a target location and load your weapon with special rounds for 2 seconds. You deal 30% less damage during this time, but damage you deal CRIPPLES for 1 second: 50% slower movement, 50% shorter dodges, and no dashes." } },
        { "DreadfulFixation", new[] { "Set a piercing gaze on a target, ROOTING them for 2 seconds. No hit roll." } },
        { "TrueInversion", new[] { "Channel for up to 2 seconds to invert an ally's mind: while it lasts, any strain they would gain they lose instead. Any damage on you breaks the channel." } },
        { "MinutesTurnToCenturies", new[] { "Target an ally or yourself, slowing their actions during the windup before relieving 50 of their strain." } },
        { "Trammels", new[] { "Ensnare enemies at the target area, dealing damage and rooting them for 2 seconds." } },
        { "WitnessToTheEnd", new[] { "Linked from Fate Encumbers Its Prey (only straight after it): fire a final heavy shot that also deals 20% of the target's missing health, then come back down." } },
        { "RefractionCloak", new[] { "Become Hidden for 5 seconds: enemies can't target you. Taking damage ends it early." } },
        { "Soulseeker", new[] { "Fire a shot and project your mind into it, beginning a CHANNEL. While channeling, send the bullet on up to 4 times to an enemy it can see (not the one it just hit), each a moment after the last, damaging and stunning each one." } },
        { "UnmakeTheHarm", new[] { "Target an ally or yourself: after 2 seconds they heal 15 plus 30% of their missing health." } },
        { "RegenerationSeal", new[] { "Etch a healing seal onto an ally: it heals 50 health over 4 seconds. If they take damage the seal breaks, ending the heal early but stunning the attacker for 1 second." } },
        { "DeathSentence", new[] { "Wind up (losing sight of the target breaks it), then telekinetically grab the enemy and channel for up to 3 seconds, pulling it to you. An airborne target is instead pulled straight to the ground at quadruple speed and takes double fall damage." } },
        { "Savior", new[] { "Dash to an ally, granting them 50% Block, while you wind up a stomp that damages, stuns and pushes away every enemy within 7m." } },
        { "Banishment", new[] { "Punch an enemy extremely high into the air: it falls 9m and takes the fall damage." } },
        { "CognitiveBurden", new[] { "Take up to 50 of an ally's strain onto yourself and become Burdened for 3 seconds. The first hit an enemy lands on you while Burdened hands them that strain, and Burdened ends." } },
        { "You", new[] { "Attach a chain to an enemy for 3 seconds. If it ends up more than 5m from you by any means, it is yanked back after a short delay, taking damage and a stun." } },
        { "AMillionCuts", new[] { "Dash to a target and strike it 15 times over 2 seconds, each strike a small hit and a brief stun. Once started it can't be cancelled (damage on you still breaks it)." } },
        { "Mesmerize", new[] { "Drastically raise your dodge for a moment. The first attack on you is countered before any dodge, blinking you to the attacker for up to 4 rapid strikes." } },
        { "TorrentOfStrife", new[] { "Emit a wave of strife in front of you, adding 40 strain to every enemy it hits." } },
        { "Sanctity", new[] { "Emit a dome of protection around you for 1.5 seconds. Projectiles headed into it are drawn to you, and melee attacks on allies inside it hit you instead." } },
        { "BehemothsArrival", new[] { "Blink to a point and slam down: every enemy within 3m takes a heavy hit, is stunned and is knocked into the air, taking fall damage when it lands." } },
        { "SwiftEngagement", new[] { "An incredibly fast strike that costs 15 strain." } },
        { "EtchingOfVoracity", new[] { "Sacrifice 25 health to shed 35 strain." } },
        { "Wrath", new[] { "Enter Wrath for 6 seconds: your abilities cost no strain and deal 40% more damage, but you can't Block. Can't be used during Battle Trance, and Battle Trance can't be used during Wrath." } },
        { "RapidSlices", new[] { "Quick melee attack that costs strain. Follow-up: press Space to slice again. Slicing the same target again halves the strain cost, up to 4 more slices." } },
        { "MarkOfTheUnmaker", new[] { "Fire a shot that applies a stack of Unmake. If the target already has 3 stacks, they are spent instead: the target is Fated for 1 second, then Unravels, whatever its strain. Transcend (hold its key, +15 strain): you are hidden while you wind up." } },
        { "Extricate", new[] { "Fire a heavy shot whose recoil blasts you 5m backwards, away from the target." } },
        { "Flurry", new[] { "Enter a Flurry for 4 seconds: 150% faster actions and +50% dodge, but every ability except your basic attack is locked." } },
        { "SkywardDemise", new[] { "Leap forward and high into the air and hover there for 2.5 seconds, dealing 50% more damage. You can act but not move up there. Using an ability from the air ends the hover once it lands; taking damage knocks you down, with fall damage." } },
        { "TrackingShot", new[] { "Enter intense focus, tracking your target. If you aren't interrupted by damage or crowd control, fire a shot that pierces terrain and 50% block." } },
        { "TakeAim", new[] { "Take aim for up to 3 seconds. The first enemy that starts an action within Snipe's range and sight gets sniped as a reaction. You can keep acting while aiming." } },
        { "Unleash", new[] { "Shunt Entropy into a shockwave around you, stunning enemies and adding strain to them." } },
        { "Neurosis", new[] { "Entropy Beast: at maximum Entropy, become UNSTOPPABLE and transform into Diverged form." } },
        { "Regression", new[] { "At 0 Entropy in Diverged form, become UNSTOPPABLE and transform back into Composed form.", "At 0 Strain in Diverged form, become UNSTOPPABLE and transform back into Composed form." } },
        { "TermoulsMonolith", new[] { "Summon a Makina, The Monolith, which drops from the sky onto the target point at once, crashing down on enemies within 5m. Targeted abilities used on a Makina go on half their cooldown.", "Summon a Makina, The Monolith, which drops from the sky onto the target point at once, crashing down on enemies within 5m and knocking them into the air. Targeted abilities used on a Makina go on half their cooldown." } },
        { "Monolith/CrashDown", new[] { "The Monolith rises into the air, then crashes down at the target point, damaging and stunning enemies within 5m and knocking them 1.5m into the air. Damage while it is up knocks it out of the air.", "The Monolith rises diagonally into the air above the target point, then crashes straight down onto it, damaging and stunning enemies within 5m and knocking them 1.5m into the air. Damage while it is up knocks it out of the air." } },
        { "Monostep", new[] { "A fast 4m dash, then 75% more movement speed for 1 second.", "A fast 4m dash, straight through walls and cover, then 75% more movement speed for 1 second." } },
        { "ADuet", new[] { "Dash up to 6m to an enemy and strike them. If the strike breaks a weakpoint, this ability's cooldown resets.", "Dash up to 6m to an enemy, straight through walls and cover, and strike them. If the strike breaks a weakpoint, this ability's cooldown resets." } },
        { "Monarch/Incineration", new[] { "Flies up and toward its target over the windup until it is within 12m, then fires a continuous beam for 3 seconds that deals massive damage. Then flies back down.", "Flies up and toward its target over the windup until it is within 12m, then fires a continuous beam for 3 seconds that deals massive damage. Losing sight of the target interrupts it. Then flies back down." } },
        { "Stutter", new[] { "A near-instant jolt that interrupts the target's windup or charge. Deals no damage and costs you 15 strain.", "A near-instant jolt that interrupts the target's windup or charge, and breaks their Block: it comes down and can't be used for 2 seconds. Deals no damage and costs you 15 strain." } },
        { "BattleTrance", new[] { "Briefly enter a trance: sheds strain and speeds up your actions. Enables Final Cut." } },
        { "FinalCut", new[] { "Trance only. A finishing blow that deals more damage the more health the target is missing. A kill extends your trance by 3 seconds.", "Trance or Wrath only. A finishing blow that deals more damage the more health the target is missing. A kill extends your Trance or Wrath by 3 seconds." } },
        { "Brace", new[] { "Raise your guard for +50% block for 5 seconds. Hits don't wear it down.", "Raise your guard for +50% block for 5 seconds and become immune to stun (except Unravel). Hits don't wear it down." } },
        { "Subjugate", new[] { "Become immune to stun and grab a target, stunning it for 2.5s and carrying it with you. While you hold it you can only move, and you headbutt it every 0.5s for 10 damage; after each headbutt you can let go early. When you let go or the stun ends, wind up a short throw that hurls it away for 15 damage.", "Become Unstoppable while you wind up (no stun or interrupt can stop you, except Unravel), then grab a target, stunning it for 2.5s and carrying it with you. While you hold it you are immune to stun and can only move, and you headbutt it every 0.5s for 10 damage; after each headbutt you can let go early. When you let go or the stun ends, pick a direction and wind up a short throw that hurls it away for 15 damage." } },
        { "PhantomStrike", new[] { "Dash to the target and slash it, marking it (attacks hit it more easily). A wall in the way stops the dash short." } },
        { "Block", new[]
            {
                "Raise your guard for a moment (costs 20 strain): +50% block and immune to stun. Getting hit while guarding lets you act again right away. Follow-up: press Space to block again.",
                "Raise your guard for 1 second (costs 20 strain, even past your max): +50% block and immune to stun, except Unravel. Getting hit while guarding lets you act again right away. Follow-up: press Space to block again.",
                "Raise your guard for 1 second (costs 20 strain, even past your max): +50% block and immune to stun, except Unravel. Getting hit while guarding lets you act again right away, but a heavy hit puts Block on cooldown for 1s. Follow-up: press Space to block again. Transcend (hold its key, +15 strain): blocks all damage and heavy hits don't put it on cooldown.",
                "Raise your guard for 1 second (costs 20 strain, even past your max): +50% block, and stuns that land last half as long. Getting hit while guarding lets you act again right away, but a heavy hit puts Block on cooldown for 1s. Follow-up: press Space to block again. Transcend (hold its key, +15 strain): Block goes to 100% (block-piercing hits still get through), stuns don't land, and heavy hits don't put it on cooldown."
            }
        },
        { "Dash", new[] { "Dash toward a point as fast as a dodge, up to your dash distance (costs 20 strain). You can't act until you land.", "Key G. Dash toward a point as fast as a dodge, up to your dash distance (costs 20 strain). You can't act until you land. Transcend (hold G, +15 strain): dash 80% further, much faster." } },
        { "SteadyStrikes", new[]
            {
                "A deliberate, steady melee strike. Follow-up: strike the same target again right after (Space) for an empowered blow that costs 20 strain, always hits and pierces 25% block.",
                "A deliberate, steady melee strike. Transcend (hold its key, +12 strain): an empowered blow that always hits and pierces 25% block.",
                "A deliberate, steady melee strike. Transcend (hold its key, 20 strain): an empowered blow that always hits and pierces 25% block."
            }
        },
    };

    /// <summary>Unstoppable for a windup (SelfStatusesDuringWindup: its Duration is ignored): no stun or interrupt but Unravel.</summary>
    private static StatusSpec UnstoppableWindup() { return new StatusSpec { Id = StatusIds.Unstoppable, Duration = 0f }.With(StatusFlags.Unstoppable); }

    /// <summary>A patch helper: change the status 'id' in a list of status specs, if it is there.</summary>
    private static void PatchStatus(List<StatusSpec> specs, string id, System.Action<StatusSpec> patch)
    {
        if (specs == null) return;
        foreach (var s in specs) if (s != null && s.Id == id) patch(s);
    }

    /// <summary>A unit patch helper: add abilities the unit lacks, right after 'after' if it has that one, else at the end.</summary>
    private static void AddActions(UnitDefinition u, ActionDefinition after, params ActionDefinition[] actions)
    {
        int at = after != null ? u.Actions.IndexOf(after) : -1;
        foreach (var a in actions)
        {
            if (a == null || u.Actions.Contains(a)) continue;
            if (at >= 0) u.Actions.Insert(++at, a); else u.Actions.Add(a);
        }
    }

    /// <summary>
    /// New abilities for a class, added after DataVersion froze: each is put on the unit once, the first time this runs
    /// with it (after 'after' if it has that one, else at the end), and remembered in UnitDefinition.GrantedActions, so
    /// one removed in the Inspector stays removed.
    /// </summary>
    private static void Grant(UnitDefinition u, ActionDefinition after, params ActionDefinition[] actions)
    {
        if (u.GrantedActions == null) u.GrantedActions = new List<string>();
        bool changed = false;
        int at = after != null ? u.Actions.IndexOf(after) : -1;
        foreach (var a in actions)
        {
            if (a == null || u.GrantedActions.Contains(a.Id)) continue;
            u.GrantedActions.Add(a.Id);
            if (!u.Actions.Contains(a)) { if (at >= 0) u.Actions.Insert(++at, a); else u.Actions.Add(a); }
            changed = true;
        }
        if (changed) CombatTestSceneBuilder.MarkDirty(u);
    }

    /// <summary>patches: per version, what that version changed on this class (see DataVersion).</summary>
    private static UnitDefinition Unit(string cls, System.Action<UnitDefinition> init, Dictionary<int, System.Action<UnitDefinition>> patches = null)
    {
        var u = CombatTestSceneBuilder.GetOrCreate<UnitDefinition>("Assets/Units/" + ActionFolder(cls) + "/" + cls + ".asset", x => { init(x); x.DataVersion = DataVersion; });
        if (u.DataVersion < DataVersion)
        {
            if (u.DataVersion < PatchBaseline)
            {
                CombatTestSceneBuilder.ResetToDefaults(u);
                init(u);
            }
            else if (patches != null)
                for (int v = u.DataVersion + 1; v <= DataVersion; v++) { System.Action<UnitDefinition> p; if (patches.TryGetValue(v, out p)) p(u); }
            u.DataVersion = DataVersion;
            CombatTestSceneBuilder.MarkDirty(u);
        }
        EnsureUniversal(u);
        return u;
    }

    private static void Attack(ActionDefinition a, string id, string name, string behavior, float range, float windup, float recovery,
                               float damage, float accuracy, float stun, float strain, bool heavy = false, bool melee = false)
    {
        a.Id = id; a.DisplayName = name; a.BehaviorId = behavior;
        a.Targeting = TargetType.Enemy; a.Range = range; a.IsRanged = !melee;
        a.Windup = windup; a.Recovery = recovery;
        a.Impact = heavy ? ImpactType.Heavy : ImpactType.Light;
        a.Damage = damage; a.BaseAccuracy = accuracy; a.StunDuration = stun;
        a.StrainOnTarget = strain;   // every attack builds strain on what it hits: roughly half its damage, more for heavy blows
    }

    /// <summary>A status the holder's next 'uses' abilities spend within 'seconds' (StatusFlags.SpentOnAbility), taking 'stat' to
    /// nothing on each (Clear and Steady: Windup; Third Intention: Recovery).</summary>
    private static StatusSpec NextAbilities(string id, float seconds, int uses, ActionStat stat, StatusLook look)
    {
        return new StatusSpec
        {
            Id = id, Duration = seconds, Uses = uses, Flags = StatusFlags.SpentOnAbility, Look = look,
            ActionModifiers = new List<ActionModifier> { new ActionModifier("", stat, ModOp.Multiply, 0f) },
        };
    }

    private static void SelfBuff(ActionDefinition a, string id, string name, string behavior, float windup, float recovery, float cooldown, StatusSpec status)
    {
        a.Id = id; a.DisplayName = name; a.BehaviorId = behavior;
        a.Targeting = TargetType.Self; a.IsRanged = false;
        a.Windup = windup; a.Recovery = recovery; a.Cooldown = cooldown;
        a.Damage = 0f; a.StunDuration = 0f;
        a.SelfStatuses = new List<StatusSpec> { status };
    }
}
