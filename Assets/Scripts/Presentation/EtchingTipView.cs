using System.Collections.Generic;
using System.Linq;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>What shows beside an Etching on hover (StatusTipStack.Show): the abilities it is etched onto, its words
    /// (for one a unit has: a choice's are on its card), its numbers one under the other, then a popup for each status its
    /// words name. Its name is on the Etching itself.</summary>
    public class EtchingStats
    {
        public List<ActionDefinition> On = new List<ActionDefinition>();
        public string Body;      // its Description; null: it is said where the Etching is
        public List<TipCell> Cells;
        public string Note;      // what its granted Transcend makes of the ability it is on
        public string Warning;
        public List<string> Statuses;

        /// <summary>Nothing to show on its own card (its statuses may still have theirs).</summary>
        public bool Empty { get { return On.Count == 0 && Cells.Count == 0 && string.IsNullOrEmpty(Body) && string.IsNullOrEmpty(Note) && string.IsNullOrEmpty(Warning); } }
    }

    /// <summary>An Etching's numbers, which its Description leaves out: what it changes (its modifiers, named by the stat:
    /// StatText) and what its own rule does (EtchingNumbers).</summary>
    public static class EtchingTipView
    {
        /// <param name="body">Its Description as the screen words it (EtchingRichText): the statuses it names.</param>
        /// <param name="owned">A unit has it, as a tile: its Description shows here.</param>
        /// <param name="on">The abilities it is on (two for a pair); null or empty: none yet.</param>
        /// <param name="note">What its granted Transcend changes on that ability.</param>
        public static EtchingStats Stats(EtchingDefinition e, string body, IEnumerable<ActionDefinition> on = null, string note = null, bool scorched = false, bool owned = false)
        {
            var cells = Cells(e);
            var s = new EtchingStats
            {
                Body = owned ? body : null, Cells = cells, Note = note, Statuses = StatusRichText.PopupIds(new[] { body }, StatusRichText.TermsIn(cells.Select(c => c.Label))),
                Warning = scorched ? GameText.Get("tip.etching_scorched", "(mindscorched: no effect)") : null,
            };
            if (on != null) s.On.AddRange(on.Where(a => a != null));
            return s;
        }

        /// <summary>Its numbers: what it does, in order of what matters, then what it costs, with its own wording changes
        /// (TipOverrides) applied.</summary>
        public static List<TipCell> Cells(EtchingDefinition e)
        {
            var cells = Worked(e);
            if (e != null) cells.RemoveAll(c => !ActionDefinition.TipOverride.Apply(e.TipOverrides, ref c.Label, ref c.Value));
            return cells;
        }

        /// <summary>The same lines as worked out, before its TipOverrides (the Tuning window lists these).</summary>
        public static List<TipCell> Worked(EtchingDefinition e)
        {
            var effects = new List<TipCell>();
            var cost = new List<TipCell>();
            if (e == null) return effects;
            foreach (var m in e.UnitModifiers) effects.Add(Cell(StatText.Name(m.Stat), StatText.Share(m)));
            foreach (var m in e.WhenModifiers) effects.Add(Cell(Label(e, m), StatText.Share(m)));
            foreach (var m in e.ActionModifiers)
                if (IsCost(m.Stat)) cost.Add(Cell(Label(e, m), StatText.Share(m)));
                else effects.Add(Cell(Label(e, m), StatText.Share(m)));
            foreach (var m in e.FallbackActionModifiers) cost.Add(Cell(GameText.Format("etch.tip.fallback", "{0} if Free", Label(e, m)), StatText.Share(m)));
            foreach (var l in EtchingNumbers.Of(e).Lines) (l.Group == StatGroup.Cost ? cost : effects).Add(Cell(l.Label, l.Value));

            effects.AddRange(cost);
            return effects;
        }

        /// <summary>Its numbers in a line, for where it is only mentioned (an ability popup's ETCHED notes): " (Damage +30%)";
        /// empty for one with none.</summary>
        public static string Inline(EtchingDefinition e)
        {
            if (e == null) return "";
            var cells = Cells(e).Select(c => c.Label + " " + c.Value).ToArray();
            return cells.Length == 0 ? "" : GameText.Format("etch.tip.inline", " <color=#9FB0C8>({0})</color>", string.Join(", ", cells));
        }

        private static TipCell Cell(string label, string value) { return new TipCell { Label = label, Value = value }; }

        private static bool IsCost(ActionStat s) { return s == ActionStat.StrainOnSelf || s == ActionStat.HealthCost || s == ActionStat.TranscendStrain; }

        /// <summary>A change to one ability's number: the number's name alone when the Etching goes on an ability; with the ability's
        /// ("Dash strain cost"), or "Abilities' range", when it is unit-wide.</summary>
        private static string Label(EtchingDefinition e, ActionModifier m)
        {
            bool onOne = e.Scope != EtchingScope.Unit || e.Slot != EtchingSlot.None;
            return onOne && string.IsNullOrEmpty(m.ActionId) ? StatText.Name(m.Stat) : StatText.Label(m, id => AbilityTipView.Title(id.Replace('_', ' ')));
        }
    }
}
