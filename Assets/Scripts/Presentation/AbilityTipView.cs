using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>One cell of an ability popup: a number and the standard blurb under it (StatKinds), marked when the unit's
    /// upgrades changed it.</summary>
    public class TipCell
    {
        public string Label, Value;
        public bool Modified;
        public int Headline;   // StatKind.Headline: how strongly it wants a big cell
    }

    /// <summary>One group of an ability popup: a heading over cells, then any notes or plain text.</summary>
    public class TipSection
    {
        public string Title;
        public TipSectionKind Kind = TipSectionKind.Grid;
        public readonly List<TipCell> Cells = new List<TipCell>();
        public readonly List<string> Notes = new List<string>();
        public string Text;   // a block of plain text under the cells (Details)
        public void Add(string label, string value, bool modified = false, int headline = 0) { Cells.Add(new TipCell { Label = label, Value = value, Modified = modified, Headline = headline }); }
    }

    /// <summary>How a section is drawn: Chips (small, across the top: how it is used), Headline (the few big cells), Grid
    /// (the rest of its numbers), Text (notes only).</summary>
    public enum TipSectionKind { Chips, Headline, Grid, Text }

    /// <summary>
    /// An ability's popup, built once for every place that shows one (the battle's orders panel, the campaign screens):
    ///   USE        chips: what it targets, its area, windup, recovery, cooldown, range, channel or charge, impact.
    ///   (headline) up to three big cells: the ability's own pick (ActionDefinition.HeadlineStats), else its most telling
    ///              numbers by their kind's Headline weight.
    ///   STATS      every other number it has: its behavior's (Describe: AbilityTip.Stat), and each status it puts out:
    ///              "<Status> Duration" and what it changes ("Move Speed -50%"; "Your ..." on its user).
    ///   COST       strain, energy, health, HYSTERIA, its Transcend.
    ///   STATUS EFFECTS / DETAILS / ETCHED: what its statuses do in words, the asset's Details, the Etchings on it.
    /// Every label is a standard one (StatKinds, StatText) and goes through the ability's TipOverrides. The words of what
    /// it does are its Description; numbers stay down here.
    /// </summary>
    public static class AbilityTipView
    {
        public const int MaxHeadline = 3;

        /// <summary>The popup's sections for 'def' ('who': its numbers are that unit's, Etchings and rituals in; 'sim': battle rules).</summary>
        public static List<TipSection> Build(ActionDefinition def, Unit who = null, BattleSimulation sim = null)
        {
            System.Func<ActionStat, float> V = s => who != null ? who.ActionStat(def, s) : Stats.Base(def, s);
            System.Func<ActionStat, bool> changed = s => who != null && Mathf.Abs(V(s) - Stats.Base(def, s)) > 1e-3f;
            float lasts = who != null ? who.DurationScale(def) : 1f;
            var sections = new List<TipSection>();

            // ---- the numbers, typed: its behavior's, then its statuses'
            var behavior = ActionBehaviors.Get(def.BehaviorId);
            var tip = new AbilityTip(def, who, sim);
            ActionBehavior.DescribeNumbers(tip, behavior);

            var use = new TipSection { Title = GameText.Get("tip.section.use", "USE"), Kind = TipSectionKind.Chips };
            System.Action<string, float, ActionStat?> useStat = (kind, v, of) =>
            {
                var k = StatKinds.Get(kind);
                use.Add(StatKinds.Label(k), StatKinds.Format(k.Unit, v), of.HasValue && changed(of.Value));
            };
            use.Add(StatKinds.Label(StatKinds.Get("target")), TargetKind(def));
            if (def.Shape == AreaShape.Circle && V(ActionStat.AreaRadius) > 0f) useStat("radius", V(ActionStat.AreaRadius), ActionStat.AreaRadius);
            if (def.Shape == AreaShape.Cone) { useStat("cone", def.ConeAngle, null); useStat("range", V(ActionStat.AreaRadius), ActionStat.AreaRadius); }
            if (def.Shape == AreaShape.Line && def.Targeting == TargetType.Position) useStat("width", def.LineWidth, null);
            if (def.Shape == AreaShape.Circle && def.AreaHeight > 0f) useStat("dome_height", def.AreaHeight, null);
            if (def.Targeting != TargetType.Self && def.Targeting != TargetType.None && def.BehaviorId != "dash" && def.Shape != AreaShape.Cone) useStat("range", V(ActionStat.Range), ActionStat.Range);
            if (def.IsCharge) useStat("max_charge", def.MaxChargeSeconds, null);
            if (def.ChannelSeconds > 0f) useStat("max_channel", def.ChannelSeconds, null);
            useStat("windup", V(ActionStat.Windup), ActionStat.Windup);
            useStat("recovery", V(ActionStat.Recovery), ActionStat.Recovery);
            if (V(ActionStat.Cooldown) > 0f) useStat("cooldown", V(ActionStat.Cooldown), ActionStat.Cooldown);
            foreach (var l in tip.Lines.Where(l => l.Group == StatGroup.Use)) use.Add(l.Label, l.Value, l.Modified);
            if (def.AuraSeconds > 0f && def.ChannelSeconds <= 0f && !tip.Lines.Exists(l => l.Kind == "zone_duration"))
                tip.Stat("zone_duration", def.AuraSeconds * lasts);

            var stats = new TipSection { Title = GameText.Get("tip.section.stats", "STATS") };
            foreach (var l in tip.Lines.Where(l => l.Group == StatGroup.Effect)) stats.Add(l.Label, l.Value, l.Modified, l.Headline);
            var statusHeadline = StatKinds.Get("status_duration").Headline;
            foreach (var s in def.SelfStatuses) if (s != null) AddStatus(stats, s, true, null, lasts, statusHeadline);
            foreach (var s in def.TargetStatusesOnHit) if (s != null) AddStatus(stats, s, false, null, lasts, statusHeadline);
            if (def.TargetStatusesDuringWindup != null) foreach (var s in def.TargetStatusesDuringWindup) if (s != null) AddStatus(stats, s, false, GameText.Get("tip.status.the_windup", "the windup"), 1f, 0);
            if (def.SelfStatusesDuringWindup != null) foreach (var s in def.SelfStatusesDuringWindup) if (s != null) AddStatus(stats, s, true, GameText.Get("tip.status.the_windup", "the windup"), 1f, 0);
            if (def.AuraStatuses != null) foreach (var s in def.AuraStatuses) if (s != null) AddStatus(stats, s, false, GameText.Get("tip.status.while_inside", "while inside"), 1f, 0);

            // ---- what it costs
            var cost = new TipSection { Title = GameText.Get("tip.section.cost", "COST") };
            System.Action<string, float, string, bool> costStat = (kind, v, subject, mod) =>
            {
                var k = StatKinds.Get(kind);
                cost.Add(StatKinds.Label(k, subject), StatKinds.Format(k.Unit, v), mod);
            };
            if (V(ActionStat.StrainOnSelf) > 0f) costStat("strain_cost", V(ActionStat.StrainOnSelf), null, changed(ActionStat.StrainOnSelf));
            if (V(ActionStat.StrainOnSelf) < 0f) costStat("strain_shed", -V(ActionStat.StrainOnSelf), null, changed(ActionStat.StrainOnSelf));
            if (V(ActionStat.EnergyCost) > 0f) costStat("energy_cost", V(ActionStat.EnergyCost), null, changed(ActionStat.EnergyCost));
            if (def.EnergyGain > 0f) costStat("energy_gain", def.EnergyGain, null, false);
            if (def.IsCharge && def.ChargeStrainPerSecond > 0f) costStat("charge_strain", def.ChargeStrainPerSecond, null, false);
            if (V(ActionStat.HealthCost) > 0f) costStat("health_cost", V(ActionStat.HealthCost), null, changed(ActionStat.HealthCost));
            if (def.HysteriaOnUse > 0) costStat("hysteria_cost", def.HysteriaOnUse, null, false);
            if (who != null ? who.CanTranscend(def) : def.CanTranscend)
            {
                costStat("transcend_cost", who != null ? who.TranscendStrainOf(def) : def.TranscendStrain, null, false);
                if (def.TranscendCooldown >= 0f) costStat("transcend_cooldown", def.TranscendCooldown, null, false);
            }
            foreach (var l in tip.Lines.Where(l => l.Group == StatGroup.Cost)) cost.Add(l.Label, l.Value, l.Modified);

            // ---- the ability's own wording changes (TipOverrides) on every cell, then the headline picked out of the stats
            foreach (var sec in new[] { use, stats, cost }) ApplyOverrides(def, sec);
            var headline = new TipSection { Title = "", Kind = TipSectionKind.Headline };
            var picks = new List<TipCell>();
            if (def.HeadlineStats != null && def.HeadlineStats.Count > 0)
            {
                foreach (var want in def.HeadlineStats)
                {
                    if (string.IsNullOrEmpty(want) || picks.Count >= MaxHeadline) continue;
                    var c = stats.Cells.Find(x => string.Equals(x.Label, want.Trim(), System.StringComparison.OrdinalIgnoreCase));
                    if (c != null && !picks.Contains(c)) picks.Add(c);
                }
            }
            else picks = stats.Cells.Where(c => c.Headline > 0).OrderByDescending(c => c.Headline).Take(MaxHeadline).ToList();
            foreach (var c in picks) { headline.Cells.Add(c); stats.Cells.Remove(c); }

            sections.Add(use);
            if (headline.Cells.Count > 0) sections.Add(headline);
            if (stats.Cells.Count > 0) sections.Add(stats);
            if (cost.Cells.Count > 0) sections.Add(cost);

            // What each of its statuses does, in words (StatusGlossary: edited in Tuning & Text > Statuses).
            var glossary = new TipSection { Title = GameText.Get("tip.section.status_effects", "STATUS EFFECTS"), Kind = TipSectionKind.Text };
            foreach (var g in StatusGlossary.For(def))
                if (!StatusDisplay.IsHidden(g.Key)) glossary.Notes.Add(StatusDisplay.NameOf(g.Key).ToUpperInvariant() + " - " + g.Value);
            if (glossary.Notes.Count > 0) sections.Add(glossary);

            if (!string.IsNullOrEmpty(def.Details)) sections.Add(new TipSection { Title = GameText.Get("tip.section.details", "DETAILS"), Kind = TipSectionKind.Text, Text = def.Details.Trim() });

            // The Etchings on this ability, last. Unit-wide ones (even those that change every ability) are in UnitPanel's list.
            if (who != null && who.Etchings != null)
            {
                var etched = new TipSection { Title = GameText.Get("tip.section.etched", "ETCHED"), Kind = TipSectionKind.Text };
                var composed = who.KnownActions().FirstOrDefault(a => a.DivergedVersion == def);   // the Forsaken: a Diverged form's Etchings are its Composed one's
                foreach (var n in EtchingStacks.Of(who.Etchings))
                    if (n.Key.ActionId == def.Id || (composed != null && n.Key.ActionId == composed.Id)) etched.Notes.Add(n.Key.Name + EtchingStacks.Times(n.Value) + ": " + n.Key.Description);
                if (etched.Notes.Count > 0) sections.Add(etched);
            }
            return sections;
        }

        /// <summary>
        /// A status the ability puts out, as cells in the stat grid: "<Status> Duration", and each change it makes ("Move
        /// Speed -50%"; on the ability's user, "Your Move Speed +50%"). Two statuses changing the same thing are told apart by
        /// the status's name. What it does beyond numbers is in STATUS EFFECTS.
        /// </summary>
        private static void AddStatus(TipSection into, StatusSpec s, bool onUser, string lastsText, float scale, int headline)
        {
            if (StatusDisplay.IsHidden(s.Id)) return;
            string name = Title(StatusDisplay.NameOf(s.Id));
            var dk = StatKinds.Get("status_duration");
            string durLabel = StatKinds.Label(dk, name);
            if (!into.Cells.Exists(c => c.Label == durLabel))
                into.Add(durLabel, lastsText ?? StatKinds.Format(StatUnit.Seconds, s.Duration * scale), false, headline);
            System.Action<string, string> change = (stat, value) =>
            {
                string label = onUser ? GameText.Format("tip.status.your_stat", "Your {0}", stat) : stat;
                if (into.Cells.Exists(c => c.Label == label)) label = label + " (" + name + ")";
                into.Add(label, value);
            };
            if (s.Modifiers != null) foreach (var m in s.Modifiers) change(StatText.Name(m.Stat), StatText.Change(m));
            if (s.ActionModifiers != null) foreach (var m in s.ActionModifiers) change(StatText.Label(m, id => id.Replace('_', ' ')), StatText.Change(m));
            if (s.HealPerSecond > 0f) change(StatKinds.Label(StatKinds.Get("heal_per_second")), StatKinds.Format(StatUnit.Plain, s.HealPerSecond));
            if (Mathf.Abs(s.StrainPerSecond) > 1e-3f) change(StatKinds.Label(StatKinds.Get("strain_per_second")), StatKinds.Format(StatUnit.PerSecond, s.StrainPerSecond));
            if (s.Shield > 0f) change(StatKinds.Label(StatKinds.Get("shield")), StatKinds.Format(StatUnit.Plain, s.Shield));
        }

        /// <summary>"ROOTED" / "rooted" -> "Rooted".</summary>
        private static string Title(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var words = s.ToLowerInvariant().Split(' ');
            for (int i = 0; i < words.Length; i++) if (words[i].Length > 0) words[i] = char.ToUpperInvariant(words[i][0]) + words[i].Substring(1);
            return string.Join(" ", words);
        }

        private static void ApplyOverrides(ActionDefinition def, TipSection sec)
        {
            for (int i = sec.Cells.Count - 1; i >= 0; i--)
            {
                string label = sec.Cells[i].Label, value = sec.Cells[i].Value;
                if (!def.ApplyTipOverride(ref label, ref value)) { sec.Cells.RemoveAt(i); continue; }
                sec.Cells[i].Label = label; sec.Cells[i].Value = value;
            }
        }

        /// <summary>What the ability is aimed at, in a word or two.</summary>
        public static string TargetKind(ActionDefinition def)
        {
            switch (def.Targeting)
            {
                case TargetType.Self: return def.Shape == AreaShape.Circle ? GameText.Get("tip.target.around_you", "Around you") : GameText.Get("tip.target.self", "Self");
                case TargetType.Enemy: return def.IsRanged ? GameText.Get("tip.target.ranged_enemy", "Ranged enemy") : GameText.Get("tip.target.melee_enemy", "Melee enemy");
                case TargetType.Ally: return def.CannotTargetSelf ? GameText.Get("tip.target.another_ally", "Another ally") : GameText.Get("tip.target.ally", "Ally");
                case TargetType.AnyUnit: return def.CannotTargetSelf ? GameText.Get("tip.target.ally_or_enemy", "Ally or enemy") : GameText.Get("tip.target.any_unit", "Any unit");
                case TargetType.Position: return def.Shape == AreaShape.Line && def.BehaviorId != "dash" ? GameText.Get("tip.target.line", "Line") : def.Shape == AreaShape.Circle && def.BehaviorId != "dash" ? GameText.Get("tip.target.area", "Area") : GameText.Get("tip.target.point", "Point");
                default: return GameText.Get("tip.target.none", "None");
            }
        }

        /// <summary>A value as the popups write it: tinted the Etching colour when the unit's upgrades changed it.</summary>
        public static string ValueText(TipCell c) { return c.Modified ? "<color=#7FE6D9>" + c.Value + "</color>" : c.Value; }
    }
}
