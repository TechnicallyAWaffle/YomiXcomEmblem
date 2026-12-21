using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// CombatVfx's looks for the Duelist's fate kit (Redirected Hostility, Appel, Delusion Of Victory, Carved Into Memory,
    /// Predestination) and the Strategist's directives (Actualize, Locus of Attention, Suppress Reality, Compression, and
    /// The Fractal's Iterate and Collapsing Boundary): the AbilityFx kinds their behaviors emit. Rings, lines, sparks and a
    /// word, as the rest of CombatVfx's ability effects.
    /// </summary>
    public partial class CombatVfx
    {
        private static readonly Color FateColor = new Color(0.85f, 0.2f, 0.3f);        // NEMESIS, FATAL DUEL: blood red
        private static readonly Color DirectiveColor = new Color(0.45f, 0.8f, 1f);     // the Strategist's: cold blue
        private static readonly Color FractalColor = new Color(0.7f, 0.95f, 0.85f);    // The Fractal: pale jade

        /// <summary>Plays the effect for one of these kinds; false if 'f' is another kind.</summary>
        private bool PlayDirectiveFx(FxInfo f, UnitView actor, UnitView target)
        {
            Vector3 from = actor != null ? Chest(actor) : f.From + Vector3.up;
            Vector3 to = target != null ? Chest(target) : f.Center + Vector3.up;
            switch (f.Kind)
            {
                case "redirected_hostility":
                    // A red thread to the new NEMESIS and a sigil closing on it.
                    AddLine(new[] { from, to }, FateColor, 0.05f, 0.35f, 0.01f);
                    rings.Add(new RingFx { Center = f.Center, From = 1.8f, To = 0.5f, Width = 0.09f, Life = 0.4f, Color = FateColor, Segments = 3 });
                    if (target != null) AddText(Head(target) + Vector3.up * 0.3f, GameText.Get("float.nemesis", "NEMESIS"), FateColor, 17f);
                    return true;
                case "appel":
                    // A stamp of the foot: a ring out to the radius, dust, the challenge.
                    rings.Add(new RingFx { Center = f.Center, From = 0.5f, To = Mathf.Max(1f, f.Radius), Width = 0.12f, Life = 0.4f, Color = FateColor, Segments = 48 });
                    Burst(puffs, f.Center + Vector3.up * 0.1f, 14, new Color(0.6f, 0.55f, 0.5f, 0.6f), 2.5f, 0.4f, 0.5f);
                    if (actor != null) AddText(Head(actor) + Vector3.up * 0.4f, GameText.Get("float.appel", "APPEL"), FateColor, 18f);
                    return true;
                case "fatal_duel":
                    // Both duellists ringed in red, a line drawn between them.
                    AddLine(new[] { from, to }, FateColor, 0.08f, 0.5f, 0.08f);
                    if (actor != null) rings.Add(new RingFx { Center = actor.transform.position, From = 1.4f, To = 0.6f, Width = 0.08f, Life = 0.45f, Color = FateColor, Segments = 24 });
                    if (target != null) rings.Add(new RingFx { Center = target.transform.position, From = 1.4f, To = 0.6f, Width = 0.08f, Life = 0.45f, Color = FateColor, Segments = 24 });
                    AddText(Vector3.Lerp(from, to, 0.5f) + Vector3.up * 1.2f, GameText.Get("float.fatal_duel", "FATAL DUEL"), FateColor, 20f, 1.3f);
                    return true;
                case "carved_into_memory":
                    // A cut that crosses any distance: a thick red slash on the NEMESIS and a streak back to the Duelist.
                    AddLine(new[] { from, to }, FateColor, 0.03f, 0.25f);
                    AddLine(new[] { to + new Vector3(-0.7f, 0.6f, 0f), to + new Vector3(0.7f, -0.6f, 0f) }, Color.white, 0.14f, 0.35f, 0.02f);
                    Burst(sparks, to, 24, FateColor, 5f, 0.12f, 0.4f);
                    if (target != null) flashes[target] = 0.2f;
                    return true;
                case "predestined":
                    // The hit was foreseen: white light off the Duelist, the word.
                    Rays(from, Color.white, 2f, 0.3f);
                    Burst(sparks, from, 14, new Color(1f, 0.85f, 0.85f), 4.5f, 0.1f, 0.3f);
                    if (actor != null) AddText(Head(actor) + Vector3.up * 0.6f, GameText.Get("float.predestined", "PREDESTINED"), FateColor, 20f);
                    return true;
                case "actualize":
                    // Undone and remade: a ring collapsing, then one opening, on the target.
                    rings.Add(new RingFx { Center = f.Center, From = 1.6f, To = 0.2f, Width = 0.1f, Life = 0.3f, Color = SplinterColor, Segments = 32 });
                    rings.Add(new RingFx { Center = f.Center, From = 0.2f, To = 1.3f, Width = 0.12f, Life = 0.5f, Color = DirectiveColor, Segments = 32 });
                    Burst(sparks, to, 16, DirectiveColor, 3f, 0.1f, 0.4f, Vector3.up);
                    return true;
                case "locus":
                    // The mark: a square sigil on the enemy and a line from the Strategist.
                    AddLine(new[] { from, to }, DirectiveColor, 0.04f, 0.4f, 0.01f);
                    rings.Add(new RingFx { Center = f.Center, From = 0.4f, To = 1.5f, Width = 0.08f, Life = 0.5f, Color = DirectiveColor, Segments = 4 });
                    if (target != null) AddText(Head(target) + Vector3.up * 0.3f, GameText.Get("float.locus", "LOCUS"), DirectiveColor, 16f);
                    return true;
                case "suppress_reality":
                    // Reality pressed flat: a dark ring closing over the area and a pale flash.
                    rings.Add(new RingFx { Center = f.Center, From = Mathf.Max(1f, f.Radius) * 1.2f, To = 0.3f, Width = 0.2f, Life = 0.45f, Color = new Color(0.25f, 0.2f, 0.4f), Segments = 56 });
                    rings.Add(new RingFx { Center = f.Center, From = 0.3f, To = Mathf.Max(1f, f.Radius), Width = 0.08f, Life = 0.35f, Color = Color.white, Segments = 56 });
                    Burst(puffs, f.Center + Vector3.up * 0.4f, 22, new Color(0.2f, 0.15f, 0.3f, 0.8f), 2.2f, 0.5f, 0.7f);
                    return true;
                case "compression":
                    // DENSITY: rings squeezing in on the target, the word.
                    rings.Add(new RingFx { Center = f.Center, From = 2f, To = 0.3f, Width = 0.14f, Life = 0.35f, Color = DirectiveColor, Segments = 6 });
                    rings.Add(new RingFx { Center = f.Center, From = 1.4f, To = 0.2f, Width = 0.07f, Life = 0.3f, Color = Color.white, Segments = 6 });
                    if (target != null) AddText(Head(target) + Vector3.up * 0.3f, GameText.Get("float.density", "DENSITY"), DirectiveColor, 17f);
                    return true;
                case "iterate":
                    // The Fractal folds once more: a small ring and a puff of pale sparks.
                    rings.Add(new RingFx { Center = f.Center, From = 0.3f, To = 1.6f, Width = 0.06f, Life = 0.35f, Color = FractalColor, Segments = 3 });
                    Burst(sparks, from, 12, FractalColor, 2.5f, 0.08f, 0.4f, Vector3.up);
                    return true;
                case "collapsing_boundary":
                    // The boundary falls in: a ring over the radius closing on the Fractal.
                    rings.Add(new RingFx { Center = f.Center, From = Mathf.Max(1f, f.Radius), To = 0.4f, Width = 0.16f, Life = 0.6f, Color = FractalColor, Segments = 60 });
                    Burst(sparks, from, 24, FractalColor, 4f, 0.1f, 0.5f);
                    return true;
            }
            return false;
        }
    }
}
