using System;
using System.Collections.Generic;
using System.Linq;
using TacticsGame.Core;

static partial class Program
{
    static void OfferTests()
    {
        Console.WriteLine("\nUpgrade phase: the random ability offer");
        var classes = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm };
        foreach (var c in classes) c.Id = c.DisplayName;
        var catalog = Fake.Make<ContentCatalog>();
        catalog.Units = classes.ToList();
        var config = TestProgression(classes);
        config.Etchings = ProgressionConfig.DefaultEtchings(); config.EtchingsOffered = 6;
        config.AbilitiesOffered = 2;
        var roster = Progression.NewCampaign(classes, config, LoadoutStart.Default, 77);
        Progression.BeginUpgrades(roster, config, catalog);
        bool ok = true;
        for (int i = 0; i < roster.Members.Count; i++)
        {
            var m = roster.Members[i]; var def = catalog.Unit(m.Class);
            int locked = Progression.Locked(m, def).Count;
            ok &= m.AbilityOffer.Count == Math.Min(2, locked) && m.AbilityOffer.Distinct().Count() == m.AbilityOffer.Count && m.AbilityOffer.All(id => !m.Unlocked.Contains(id) && def.Actions.Any(a => a != null && a.Id == id && a != def.BasicAttack));
        }
        Check(ok, "Each member is offered min(2, locked) different locked abilities, none it owns");

        var again = Progression.NewCampaign(classes, config, LoadoutStart.Default, 77);
        Progression.BeginUpgrades(again, config, catalog);
        Check(again.Members.Select(m => string.Join(",", m.AbilityOffer)).SequenceEqual(roster.Members.Select(m => string.Join(",", m.AbilityOffer))), "The ability offer is fixed by the seed (a reload shows the same)");
        Check(roster.Members.Select(m => string.Join(",", m.Offer)).SequenceEqual(again.Members.Select(m => string.Join(",", m.Offer))), "Etching offers unchanged by the ability draw");

        var first = roster.Members[0]; var fdef = catalog.Unit(first.Class);
        var pick = fdef.Actions.First(a => a != null && a.Id == first.AbilityOffer[0]);
        Check(Progression.Learn(first, pick, config) && first.Unlocked.Contains(pick.Id) && !first.AbilityOffer.Contains(pick.Id), "Learning takes it off the offer");

        config.AbilitiesOffered = 0;
        Progression.BeginUpgrades(roster, config, catalog);
        Check(roster.Members.All(m => m.AbilityOffer.Count == Progression.Locked(m, catalog.Unit(m.Class)).Count), "AbilitiesOffered 0 offers every locked ability");
    }
}
