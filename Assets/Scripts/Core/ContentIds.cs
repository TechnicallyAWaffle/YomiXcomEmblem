using System.Collections.Generic;

namespace TacticsGame.Core
{
    /// <summary>
    /// Every id content may name that the code defines: passives (UnitDefinition.Passives) and Etching traits
    /// (EtchingDefinition.Trait). The content validator (Tools > Combat Test > Validate Content) checks asset ids against
    /// these, and editors can offer them as choices. A new passive or trait constant must be added here too.
    /// Behavior ids and AI styles have their own registries (ActionBehaviors.Ids, UnitAIs.Styles).
    /// </summary>
    public static class ContentIds
    {
        public static readonly IReadOnlyList<string> Passives = new[]
        {
            Core.Passives.StrainReliefOnDodge, Core.Passives.Ascension, Core.Passives.KarranosSigil, TerritoryRules.Territorial,
            ForsakenRules.EntropyBeast,
            StrategistPassives.ConscienceFlows, StrategistPassives.SharedForce,
            DeliverancePassives.UnravelResistance, DeliverancePassives.FreedomsEmbrace, DeliverancePassives.SplitTheMinds,
            DeliverancePassives.UnboundTime, DeliverancePassives.HuntsTheSquad,
            DeliveranceParts.PathToVictory, DeliveranceParts.PlightUponStructure, DeliveranceParts.SingleMindedPerfection,
            DeliveranceParts.LastAttachments, DeliveranceParts.SeeBeforeItself,
        };

        public static readonly IReadOnlyList<string> Traits = new[]
        {
            EtchingTraits.UntetheredToSanity, EtchingTraits.DesecrateYourBeing, EtchingTraits.AvidousMarch,
            EtchingTraits.InstinctOvertakesMethods, EtchingTraits.LucidDreams, EtchingTraits.Dissipation,
            EtchingTraits.AccelerationBypass, EtchingTraits.SteadyCenter, EtchingTraits.ClarityFromAggravation,
            EtchingTraits.SightBeyondSight, EtchingTraits.ClosingWindup, EtchingTraits.Compiled, EtchingTraits.RevengeMaxim,
            EtchingTraits.SufferBeyond, EtchingTraits.PerceptionForViolence, EtchingTraits.CannibalizeCognition,
            EtchingTraits.ImperceptibleSteps, EtchingTraits.RepetitionIsStrength, EtchingTraits.FracturesOfStress,
            EtchingTraits.Overburdened,
            EtchingCombat.Lifesteal, EtchingCombat.ClearMinded, EtchingCombat.RedHaze, EtchingCombat.BufferOverflow,
            EtchingCombat.Weights, EtchingCombat.Break, EtchingCombat.Commitment, EtchingCombat.TranscendMove,
            EtchingCombat.VoidMove, EtchingCombat.VoidDash, EtchingCombat.HeavyDash,
        };
    }

    /// <summary>
    /// Where Core reports a content mistake (an unknown id) while the game runs. In Unity: the console. Code run outside
    /// Unity (the sim tests) points Error at its own output, since Unity's logger isn't available there.
    /// </summary>
    public static class CoreLog
    {
        public static System.Action<string> Error = message => UnityEngine.Debug.LogError(message);

        private static readonly HashSet<string> reported = new HashSet<string>();

        /// <summary>Report 'message' once per 'key' (an unknown id is looked up every time its ability is used).</summary>
        public static void ErrorOnce(string key, string message)
        {
            lock (reported) { if (!reported.Add(key)) return; }
            Error(message);
        }
    }
}
