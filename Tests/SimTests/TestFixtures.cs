using System.Collections.Generic;
using System.Reflection;
using TacticsGame.Core;

/// <summary>
/// Small content made for the tests themselves, so a test of a rule doesn't depend on a shipped ability that may change or
/// go (ArchitectureAudit.md C1, Phase 8: tests build their own fixtures). Start new fixtures here.
/// </summary>
static partial class Program
{
    static ActionDefinition probeStrike;
    static UnitDefinition strategistWithProbe;

    /// <summary>A plain enemy-targeted ability with a cooldown and nothing else: no damage, stun, strain, follow-up or
    /// special rule (id "probe_strike"). For tests of rules that go on "an ability" (Etchings such as Incessant).</summary>
    static ActionDefinition ProbeStrike()
    {
        if (probeStrike != null) return probeStrike;
        var a = Fake.Make<ActionDefinition>();
        a.Id = "probe_strike"; a.DisplayName = "Probe Strike"; a.BehaviorId = "basic_attack";
        a.Targeting = TargetType.Enemy; a.Range = 15f; a.IsRanged = true;
        a.Windup = 0.3f; a.Recovery = 0.2f; a.Cooldown = 7f;
        a.Damage = 0f; a.StunDuration = 0f; a.StrainOnSelf = 0f; a.StrainOnTarget = 0f;
        a.FollowUps = new List<ActionDefinition>(); a.LinkedAbilities = new List<ActionDefinition>(); a.SelfStatusesOnHit = new List<StatusSpec>();
        a.SelfStatusesDuringWindup = new List<StatusSpec>(); a.RandomStatusesOnHit = new List<StatusSpec>(); a.SummonUnits = new List<UnitDefinition>();
        a.TipOverrides = new List<ActionDefinition.TipOverride>(); a.HeadlineStats = new List<string>(); a.StageNames = new List<string>();
        return probeStrike = a;
    }

    /// <summary>A status catalog of just these entries (the game's is an asset the tests can't load).</summary>
    static StatusCatalog FixtureCatalog(params StatusCatalog.Entry[] entries)
    {
        var c = Fake.Make<StatusCatalog>();
        c.Statuses = new List<StatusCatalog.Entry>(entries);
        return c;
    }

    /// <summary>The Strategist (the in-memory squad's) with ProbeStrike added to its class abilities. A copy: the shared
    /// squad is left as it is.</summary>
    static UnitDefinition StrategistWithProbe()
    {
        if (strategistWithProbe != null) return strategistWithProbe;
        var copy = Fake.Make<UnitDefinition>();
        foreach (var f in typeof(UnitDefinition).GetFields(BindingFlags.Public | BindingFlags.Instance)) f.SetValue(copy, f.GetValue(squad.Strategist));
        copy.Actions = new List<ActionDefinition>(squad.Strategist.Actions) { ProbeStrike() };
        return strategistWithProbe = copy;
    }
}
