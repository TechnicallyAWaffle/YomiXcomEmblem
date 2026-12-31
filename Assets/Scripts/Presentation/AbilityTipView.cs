using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>One cell of a popup: a number and the standard blurb under it (StatKinds), marked with what changed it (the
    /// unit's upgrades, or a status on it now).</summary>
    public class TipCell
    {
        public string Label, Value;
        public TipChange Change;
        public int Headline;   // StatKind.Headline: how strongly it wants a big cell
        public string Kind;    // StatKinds id, where a rule needs to know it (AbilityTipView.DropRepeats)
        public bool OfShield;  // the duration of a status that is a shield
    }

    /// <summary>One group of an ability popup: a heading over cells, then any notes or plain text.</summary>
    public class TipSection
    {
        public string Title;
        public TipSectionKind Kind = TipSectionKind.Grid;
        public readonly List<TipCell> Cells = new List<TipCell>();
        public readonly List<string> Notes = new List<string>();
        public string Text;   // a block of plain text under the cells (Details)
        public TipCell Add(string label, string value, TipChange change = TipChange.None, int headline = 0, string kind = null)
        {
            var c = new TipCell { Label = label, Value = value, Change = change, Headline = headline, Kind = kind };
            Cells.Add(c);
            return c;
        }
    }

    /// <summary>How a section is drawn: Chips (small, across the top: how it is used), Headline (the few big cells), Grid
    /// (the rest of its numbers), Text (notes only).</summary>
    public enum TipSectionKind { Chips, Headline, Grid, Text }

    /// <summary>
    /// An ability's popup, built once for every place that shows one (the battle's orders panel, the campaign screens):
    ///   USE        chips: what it targets, its area, windup, recovery, cooldown, range, channel or charge.
    ///   (headline) up to three big cells: the ability's own pick (ActionDefinition.HeadlineStats), else its most telling
    ///              numbers by their kind's Headline weight.
    ///   STATS      every other number it has: its behavior's (Describe: AbilityTip.Stat), and each status it puts out:
    ///              "<Status> Duration" and what it changes ("Move Speed -50%"; "Self ..." on its user).
    ///   COST       strain, health, HYSTERIA, its Transcend.
    ///   DETAILS / ETCHED: the asset's Details, the Etchings on it.
    /// What its statuses do in words is not a section: it is the popups beside it (TipContent.Statuses, StatusTipStack).
    /// Every label is a standard one (StatKinds, StatText) and goes through the ability's TipOverrides. The words of what
    /// it does are its Description; numbers stay down here.
    /// </summary>
    public static class AbilityTipView
    {
        public const int MaxHeadline = 3;
        private const float NoFollowupLimit = 99f;   // what assets set for no limit (Praa's Hatred)

        /// <summary>The popup's sections for 'def' ('who': its numbers are that unit's as it stands now, upgrades
        /// and statuses in; 'sim': battle rules).</summary>
        public static List<TipSection> Build(ActionDefinition def, Unit who = null, BattleSimulation sim = null)
        {
            var sections = new List<TipSection>();

            // ---- the numbers, typed: its behavior's, then its statuses'
            var behavior = ActionBehaviors.Get(def.BehaviorId);
            var tip = new AbilityTip(def, who, sim);
            System.Func<ActionStat, float> V = tip.V;
            float lasts = who != null ? who.DurationScale(def) : 1f;
            var lastsChange = tip.ChangeOf(ActionStat.Duration);
            ActionBehavior.DescribeNumbers(tip, behavior);
            // Numbers that say nothing: as many follow-ups as it likes, and a summon of one (its name says it).
            tip.Lines.RemoveAll(l => (l.Kind == "follow_ups" && l.Number >= NoFollowupLimit) || (l.Kind == "summons" && l.Number == 1f));

            var use = new TipSection { Title = GameText.Get("tip.section.use", "USE"), Kind = TipSectionKind.Chips };
            System.Action<string, float, ActionStat?> useStat = (kind, v, of) =>
            {
                var k = StatKinds.Get(kind);
                use.Add(StatKinds.Label(k), StatKinds.Format(k.Unit, v), of.HasValue ? tip.ChangeOf(of.Value) : TipChange.None, 0, kind);
            };
            use.Add(StatKinds.Label(StatKinds.Get("target")), TargetKind(def));
            if (def.Shape == AreaShape.Circle && V(ActionStat.AreaRadius) > 0f) useStat("radius", V(ActionStat.AreaRadius), ActionStat.AreaRadius);
            if (def.Shape == AreaShape.Cone) { useStat("cone", def.ConeAngle, null); useStat("range", V(ActionStat.AreaRadius), ActionStat.AreaRadius); }
            if (def.Shape == AreaShape.Line && def.Targeting == TargetType.Position) useStat("width", def.LineWidth, null);
            if (def.Shape == AreaShape.Circle && def.AreaHeight > 0f) useStat("dome_height", def.AreaHeight, null);
            if (def.Targeting != TargetType.Self && !ActionBehaviors.Get(def.BehaviorId).AimsDirection && def.Targeting != TargetType.None && def.BehaviorId != "dash" && def.Shape != AreaShape.Cone) useStat("range", V(ActionStat.Range), ActionStat.Range);
            if (def.IsCharge) tip.UnitStat("max_charge", u => def.MaxChargeSeconds / u.EffectiveActionSpeed(), def.MaxChargeSeconds, true);
            if (def.ChannelSeconds > 0f) useStat("max_channel", def.ChannelSeconds, null);
            useStat("windup", V(ActionStat.Windup), ActionStat.Windup);
            useStat("recovery", V(ActionStat.Recovery), ActionStat.Recovery);
            if (V(ActionStat.Cooldown) > 0f || tip.UsuallyHas(ActionStat.Cooldown)) useStat("cooldown", V(ActionStat.Cooldown), ActionStat.Cooldown);
            foreach (var l in tip.Lines.Where(l => l.Group == StatGroup.Use)) use.Add(l.Label, l.Value, l.Change, 0, l.Kind);
            if (def.AuraSeconds > 0f && def.ChannelSeconds <= 0f && !tip.Lines.Exists(l => l.Kind == "zone_duration"))
                tip.Lasting("zone_duration", def.AuraSeconds);

            var stats = new TipSection { Title = GameText.Get("tip.section.stats", "STATS") };
            foreach (var l in tip.Lines.Where(l => l.Group == StatGroup.Effect)) stats.Add(l.Label, l.Value, l.Change, l.Headline, l.Kind);
            var statusHeadline = StatKinds.Get("status_duration").Headline;
            foreach (var s in def.SelfStatuses) if (s != null) AddStatus(stats, s, true, null, lasts, statusHeadline, lastsChange);
            foreach (var s in def.TargetStatusesOnHit) if (s != null) AddStatus(stats, s, false, null, lasts, statusHeadline, lastsChange);
            if (def.TargetStatusesDuringWindup != null) foreach (var s in def.TargetStatusesDuringWindup) if (s != null) AddStatus(stats, s, false, GameText.Get("tip.status.the_windup", "the windup"), 1f, 0);
            if (def.SelfStatusesDuringWindup != null) foreach (var s in def.SelfStatusesDuringWindup) if (s != null) AddStatus(stats, s, true, GameText.Get("tip.status.the_windup", "the windup"), 1f, 0);
            if (def.AuraStatuses != null) foreach (var s in def.AuraStatuses) if (s != null) AddStatus(stats, s, false, GameText.Get("tip.status.while_inside", "while inside"), 1f, 0);

            DropRepeats(use, stats);

            // ---- what it costs
            var cost = new TipSection { Title = GameText.Get("tip.section.cost", "COST") };
            System.Action<string, float, string, TipChange> costStat = (kind, v, subject, mod) =>
            {
                var k = StatKinds.Get(kind);
                cost.Add(StatKinds.Label(k, subject), StatKinds.Format(k.Unit, v), mod);
            };
            if (V(ActionStat.StrainOnSelf) > 0f || (V(ActionStat.StrainOnSelf) >= 0f && tip.UsuallyHas(ActionStat.StrainOnSelf))) costStat("strain_cost", V(ActionStat.StrainOnSelf), null, tip.ChangeOf(ActionStat.StrainOnSelf));
            if (V(ActionStat.StrainOnSelf) < 0f) costStat("strain_shed", -V(ActionStat.StrainOnSelf), null, tip.ChangeOf(ActionStat.StrainOnSelf));
            if (def.IsCharge && def.ChargeStrainPerSecond > 0f) costStat("charge_strain", def.ChargeStrainPerSecond, null, TipChange.None);
            if (V(ActionStat.HealthCost) > 0f) costStat("health_cost", V(ActionStat.HealthCost), null, tip.ChangeOf(ActionStat.HealthCost));
            if (def.HysteriaOnUse > 0) costStat("hysteria_cost", def.HysteriaOnUse, null, TipChange.None);
            if (who != null ? who.CanTranscend(def) : def.CanTranscend)
            {
                costStat("transcend_cost", who != null ? V(ActionStat.TranscendStrain) : def.TranscendStrain, null, tip.ChangeOf(ActionStat.TranscendStrain));
                if (def.TranscendCooldown >= 0f) costStat("transcend_cooldown", def.TranscendCooldown, null, TipChange.None);
            }
            foreach (var l in tip.Lines.Where(l => l.Group == StatGroup.Cost)) cost.Add(l.Label, l.Value, l.Change);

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

            // What its statuses do is in the popups beside this one (TipContent.Statuses, StatusTipStack).
            if (!string.IsNullOrEmpty(def.Details)) sections.Add(new TipSection { Title = GameText.Get("tip.section.details", "DETAILS"), Kind = TipSectionKind.Text, Text = StatusRichText.Format(def.Details.Trim()) });

            // The Etchings on this ability, last. Unit-wide ones (even those that change every ability) are in UnitPanel's list.
            if (who != null && who.Etchings != null)
            {
                var etched = new TipSection { Title = GameText.Get("tip.section.etched", "ETCHED"), Kind = TipSectionKind.Text };
                var composed = who.KnownActions().FirstOrDefault(a => a.DivergedVersion == def);   // the Forsaken: a Diverged form's Etchings are its Composed one's
                foreach (var n in EtchingStacks.Of(who.Etchings))
                    if (n.Key.ActionId == def.Id || (composed != null && n.Key.ActionId == composed.Id)) etched.Notes.Add(n.Key.Name + EtchingStacks.Times(n.Value) + (n.Key.Scorched ? " " + GameText.Get("tip.etching_scorched", "(mindscorched: no effect)") : "") + ": " + EtchingRichText.Of(n.Key.Description, who) + EtchingTipView.Inline(n.Key.Definition));
                if (etched.Notes.Count > 0) sections.Add(etched);
            }
            return sections;
        }

        /// <summary>What a Schema gives the ability that uses it up.</summary>
        public static List<TipSection> Build(SchemaDefinition s)
        {
            var tip = new AbilityTip(null, null);
            s.Describe(tip);
            var stats = new TipSection { Title = GameText.Get("tip.section.stats", "STATS") };
            foreach (var l in tip.Lines) stats.Add(l.Label, l.Value, l.Change, l.Headline, l.Kind);
            foreach (var x in s.TargetStatusesOnHit) if (x != null) AddStatus(stats, x, false, null, 1f, 0);
            return new List<TipSection> { stats };
        }

        /// <summary>How hard 'def' hits (null: it hits nothing), for the look of its name and its tiles.</summary>
        public static ImpactType? ImpactOf(ActionDefinition def, Unit who = null, BattleSimulation sim = null)
        {
            if (def == null) return null;
            var tip = new AbilityTip(def, who, sim);
            ActionBehavior.DescribeNumbers(tip);
            return tip.Impact;
        }

        /// <summary>Its windup, recovery and cooldown, in that order (Kind: which).</summary>
        public static List<TipCell> Timing(ActionDefinition def, Unit who = null, BattleSimulation sim = null)
        {
            var tip = new AbilityTip(def, who, sim);
            var cells = new List<TipCell>();
            foreach (var stat in new[] { new KeyValuePair<string, ActionStat>("windup", ActionStat.Windup), new KeyValuePair<string, ActionStat>("recovery", ActionStat.Recovery), new KeyValuePair<string, ActionStat>("cooldown", ActionStat.Cooldown) })
            {
                var k = StatKinds.Get(stat.Key);
                float seconds = Mathf.Max(0f, tip.V(stat.Value));
                // No cooldown is 0s: only a windup or a recovery is "instant".
                cells.Add(new TipCell { Label = StatKinds.Label(k), Value = seconds <= 0f && stat.Value == ActionStat.Cooldown ? "0s" : StatKinds.Format(k.Unit, seconds), Change = tip.ChangeOf(stat.Value), Kind = stat.Key });
            }
            return cells;
        }

        /// <summary>
        /// A status the ability puts out, as cells in the stat grid: "<Status> Duration", and each change it makes ("Move
        /// Speed -50%"; on the ability's user, "Self Move Speed +50%"). Two statuses changing the same thing are told apart by
        /// the status's name. What it does beyond numbers is in its popup beside this one (StatusTipStack).
        /// </summary>
        private static void AddStatus(TipSection into, StatusSpec s, bool onUser, string lastsText, float scale, int headline, TipChange lastsChange = TipChange.None)
        {
            if (StatusDisplay.IsHidden(s.Id)) return;
            string name = Title(StatusDisplay.NameOf(s.Id));
            var dk = StatKinds.Get("status_duration");
            string durLabel = StatKinds.Label(dk, name);
            if (!into.Cells.Exists(c => c.Label == durLabel))
                into.Add(durLabel, lastsText ?? StatKinds.Format(StatUnit.Seconds, s.Duration * scale), lastsChange, headline, dk.Id).OfShield = s.Shield > 0f;
            System.Action<string, string> change = (stat, value) =>
            {
                string label = onUser ? GameText.Format("tip.status.self_stat", "Self {0}", stat) : stat;
                if (into.Cells.Exists(c => c.Label == label)) label = label + " (" + name + ")";
                into.Add(label, value);
            };
            // MARKED: as much more to hit as it loses Dodge. One row says it; its popup has both.
            float exposed = s.Total(StatId.IncomingAccuracy, false);
            bool dodgeSaid = exposed > 0f && Mathf.Abs(exposed + s.Total(StatId.Dodge, false)) < 1e-4f;
            if (s.Modifiers != null) foreach (var m in s.Modifiers) if (!dodgeSaid || m.Stat != StatId.Dodge) change(StatText.Name(m.Stat), StatText.Change(m));
            if (s.ActionModifiers != null) foreach (var m in s.ActionModifiers) change(StatText.Label(m, id => id.Replace('_', ' ')), StatText.Change(m));
            if (Mathf.Abs(s.Force) > 1e-4f) { var fk = StatKinds.Get("force"); change(StatKinds.Label(fk), StatKinds.Format(fk.Unit, s.Force)); }
            if (s.HealPerSecond > 0f) change(StatKinds.Label(StatKinds.Get("heal_per_second")), StatKinds.Format(StatUnit.Plain, s.HealPerSecond));
            if (Mathf.Abs(s.StrainPerSecond) > 1e-3f) change(StatKinds.Label(StatKinds.Get("strain_per_second")), StatKinds.Format(StatUnit.PerSecond, s.StrainPerSecond));
            string shield = StatKinds.Format(StatUnit.Plain, s.Shield);
            if (s.Shield > 0f && !into.Cells.Exists(c => c.Kind == "shield" && c.Value == shield)) change(StatKinds.Label(StatKinds.Get("shield")), shield);
        }

        /// <summary>
        /// Takes out numbers the popup says twice. Only while they read the same: an Etching that changes one of the two
        /// brings the other back.
        ///   - a stat already in USE;
        ///   - how far its user travels, when that is its Range;
        ///   - a plain Duration, when a status's own says it;
        ///   - a status's duration, when that is the Max Channel (a shield's stays: it can outlast a channel cut short).
        /// </summary>
        private static void DropRepeats(TipSection use, TipSection stats)
        {
            for (int i = use.Cells.Count - 1; i > 0; i--)
                if (use.Cells.FindIndex(c => c.Label == use.Cells[i].Label && c.Value == use.Cells[i].Value) < i) use.Cells.RemoveAt(i);
            System.Func<TipSection, string, TipCell, bool> says = (sec, kind, c) => sec.Cells.Exists(o => o != c && o.Kind == kind && o.Value == c.Value);
            stats.Cells.RemoveAll(c => (c.Kind == "dash" || c.Kind == "blink" || c.Kind == "teleport") && says(use, "range", c));
            stats.Cells.RemoveAll(c => (c.Kind == "duration" || c.Kind == "zone_duration") && says(stats, "status_duration", c));
            stats.Cells.RemoveAll(c => c.Kind == "status_duration" && !c.OfShield && says(use, "max_channel", c));
        }

        /// <summary>"ROOTED" / "rooted" -> "Rooted".</summary>
        public static string Title(string s)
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
                case TargetType.Position: return ActionBehaviors.Get(def.BehaviorId).AimsDirection ? GameText.Get("tip.target.direction", "Direction") : def.Shape == AreaShape.Line && def.BehaviorId != "dash" ? GameText.Get("tip.target.line", "Line") : def.Shape == AreaShape.Circle && def.BehaviorId != "dash" ? GameText.Get("tip.target.area", "Area") : GameText.Get("tip.target.point", "Point");
                default: return GameText.Get("tip.target.none", "None");
            }
        }

        /// <summary>A value as the popups write it: tinted when something changed it (its upgrades' colour, or better / worse for
        /// its user for now: Palette).</summary>
        public static string ValueText(TipCell c)
        {
            switch (c.Change)
            {
                case TipChange.Upgraded: return Tinted(c.Value, Palette.StatUpgraded);
                case TipChange.Better: return Tinted(c.Value, Palette.StatBetter);
                case TipChange.Worse: return Tinted(c.Value, Palette.StatWorse);
            }
            return c.Value;
        }

        private static string Tinted(string s, Color c) { return "<color=#" + ColorUtility.ToHtmlStringRGB(c) + ">" + s + "</color>"; }
    }
}
