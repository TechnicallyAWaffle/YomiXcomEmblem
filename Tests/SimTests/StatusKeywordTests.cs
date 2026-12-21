using System;
using System.Collections.Generic;
using System.Linq;
using TacticsGame.Core;

static partial class Program
{
    /// <summary>StatusKeywords: which statuses a piece of text names (the styled words and the popups beside ability and
    /// Etching popups).</summary>
    static void StatusKeywordTests()
    {
        Console.WriteLine("\nStatus keywords in text");
        var catalog = FixtureCatalog(
            new StatusCatalog.Entry { Id = "crippled", Name = "Crippled", Keywords = new List<string> { "Cripples", "Crippling" }, Description = "Walks slower. Can't be HASTED." },
            new StatusCatalog.Entry { Id = "crippling_rounds", Name = "Crippling Rounds", Description = "Damage CRIPPLES." },
            new StatusCatalog.Entry { Id = "quickened", Name = "Haste", Keywords = new List<string> { "Hasted" }, Description = "Faster actions." },
            new StatusCatalog.Entry { Id = "reduction", Name = "Reduction", NameInText = StatusCatalog.NameMatch.CapsOnly, Description = "Half speed." },
            new StatusCatalog.Entry { Id = "grappled", Name = "Held", NameInText = StatusCatalog.NameMatch.Never, Keywords = new List<string> { "Grappled" } },
            new StatusCatalog.Entry { Id = "evasive", Description = "Dodge more." },   // no name: its id names it
            new StatusCatalog.Entry { Id = "secret", Name = "Secret", Hidden = true, Description = "Not for the player." },
            new StatusCatalog.Entry { Id = "haste_copy", Name = "haste" });   // claims a word the first one already has

        Func<string, string> ids = t => string.Join(",", StatusKeywords.IdsIn(t, catalog).ToArray());

        Check(ids("Gain HASTE, then cripples the target.") == "quickened,crippled", "names in any case, in order (" + ids("Gain HASTE, then cripples the target.") + ")");
        Check(ids("Enter Crippling Rounds.") == "crippling_rounds", "the longest word wins (" + ids("Enter Crippling Rounds.") + ")");
        Check(ids("Hastened, crippledness, uncrippled") == "", "whole words only (" + ids("Hastened, crippledness, uncrippled") + ")");
        Check(ids("Cooldown Reduction. Apply REDUCTION.") == "reduction", "a CapsOnly name counts only in ALL CAPS (" + ids("Cooldown Reduction. Apply REDUCTION.") + ")");
        Check(ids("Held lower. Becomes grappled.") == "grappled", "a Never name doesn't count, its keywords do (" + ids("Held lower. Becomes grappled.") + ")");
        Check(ids("Become evasive.") == "evasive", "no name: the id with spaces (" + ids("Become evasive.") + ")");
        Check(ids("A Secret status.") == "", "hidden statuses are never named");
        Check(ids("<b>Strike</b> {block}: <size=12>haste</size>") == "quickened", "tags and tokens are skipped, the text between them isn't");
        Check(ids("{haste} <hasted>") == "", "a word inside a token or tag doesn't count");
        Check(ids("Deal <50% damage, gain haste") == "quickened", "a '<' that opens no tag is plain text");

        // Terms (Weakpoints, Transcend, Dodge) are found like statuses, after them; they are never a status content can apply.
        catalog.Terms = new List<StatusCatalog.Entry> { new StatusCatalog.Entry { Id = "term_weakpoints", Name = "Weakpoints", Keywords = new List<string> { "Weakpoint" }, Description = "A weak spot." } };
        catalog.Changed();
        Check(ids("Expose a weakpoint, then HASTE.") == "term_weakpoints,quickened" && catalog.IsTerm("term_weakpoints") && !catalog.IsTerm("quickened"), "a term is named in text (" + ids("Expose a weakpoint, then HASTE.") + ")");

        // Styled text (a status already coloured) is skipped when finding words to style, read when listing popups.
        string styled = "Gain <b><color=#FFFFFF>HASTE</color></b> and crippling.";
        var toStyle = StatusKeywords.Find(styled, catalog);
        Check(toStyle.Count == 1 && toStyle[0].Id == "crippled" && styled.Substring(toStyle[0].Start, toStyle[0].Length) == "crippling", "styling skips coloured text (" + toStyle.Count + ")");
        Check(ids(styled) == "quickened,crippled", "listing reads coloured text (" + ids(styled) + ")");

        // A status's own description names more statuses: they follow it, each once.
        var all = string.Join(",", StatusKeywords.WithNamed(new[] { "crippling_rounds" }, catalog).ToArray());
        Check(all == "crippling_rounds,crippled,quickened", "descriptions name more statuses, followed once each (" + all + ")");

        var conflicts = StatusKeywords.Conflicts(catalog);
        Check(conflicts.Count == 1 && conflicts[0].Contains("quickened") && conflicts[0].Contains("haste_copy"), "a word two statuses claim is a conflict (" + string.Join("; ", conflicts.ToArray()) + ")");
        Check(ids("haste") == "quickened", "the first in the catalog has a shared word");
    }
}
