using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The popup on the unit under the mouse (Assets/UI/Hud/BattleHud.uxml, "details"): its name, then a section each for
    /// its health and strain, what it is winding up, what is being wound up on it, its statuses and its passives. A section
    /// with nothing in it is hidden. Styled in BattleHud.uss.
    /// </summary>
    public class HudDetails
    {
        /// <summary>One titled section: rows of a name, a value on the right, and a note under them.</summary>
        private class Section
        {
            private readonly VisualElement box;
            private readonly List<VisualElement> rows = new List<VisualElement>();
            private int used;

            public Section(VisualElement parent, string title)
            {
                box = new VisualElement();
                box.AddToClassList("hud__details-section");
                Text("hud__details-section-title", box).text = title;
                parent.Add(box);
            }

            public VisualElement Box { get { return box; } }

            public void Begin() { used = 0; }

            /// <summary>The next row. 'color': the name's, when it comes from data (a status's); else the USS's.</summary>
            public void Row(string name, string value, string note, Color? color = null)
            {
                if (used == rows.Count)
                {
                    var row = new VisualElement();
                    row.AddToClassList("hud__details-row");
                    var head = new VisualElement();
                    head.AddToClassList("hud__details-row-head");
                    Text("hud__details-row-name", head);
                    Text("hud__details-row-value", head);
                    row.Add(head);
                    Text("hud__details-note", row);
                    box.Add(row);
                    rows.Add(row);
                }
                var r = rows[used++];
                r.RemoveFromClassList("hidden");
                var label = (Label)r[0][0];
                label.text = name;
                label.style.color = color.HasValue ? new StyleColor(color.Value) : new StyleColor(StyleKeyword.Null);
                ((Label)r[0][1]).text = value ?? "";
                UiSpace.Show(r[1], !string.IsNullOrEmpty(note));
                ((Label)r[1]).text = note ?? "";
            }

            public void End()
            {
                for (int i = used; i < rows.Count; i++) rows[i].AddToClassList("hidden");
                UiSpace.Show(box, used > 0);
            }
        }

        private readonly VisualElement root;
        private readonly Label name, healthValue, strainLabel, strainValue;
        private readonly HudBar health, strain;
        private readonly Section windup, threats, statuses, passives;
        private string windupClass;

        public HudDetails(VisualElement root)
        {
            this.root = root;
            name = root.Q<Label>("detailsName");
            root.Q<Label>("detailsHealthLabel").text = GameText.Get("hud.details.health", "Health");
            healthValue = root.Q<Label>("detailsHealthValue");
            health = root.Q<HudBar>("detailsHealth");
            strainLabel = root.Q<Label>("detailsStrainLabel");
            strainValue = root.Q<Label>("detailsStrainValue");
            strain = root.Q<HudBar>("detailsStrain");
            var sections = root.Q("detailsSections");
            sections.Clear();
            windup = new Section(sections, GameText.Get("hud.details.section.windup", "WINDING UP"));
            threats = new Section(sections, GameText.Get("hud.details.section.threats", "TARGETED BY"));
            statuses = new Section(sections, GameText.Get("hud.details.section.statuses", "STATUS EFFECTS"));
            passives = new Section(sections, GameText.Get("hud.details.section.passives", "PASSIVES"));
        }

        private static Label Text(string cls, VisualElement into)
        {
            var l = new Label();
            l.AddToClassList(cls);
            into.Add(l);
            return l;
        }

        public void Hide() { root.AddToClassList("hidden"); }

        /// <summary>Show 'r' as of 'clock' (the playback clock), and 'incoming', what is being wound up on it.</summary>
        public void Show(UnitHudModel m, UnitHudModel.UnitReadout r, float clock, List<CombatVfx.Threat> incoming)
        {
            root.RemoveFromClassList("hidden");
            bool squad = r.Team == Team.Player;
            root.EnableInClassList("hud__details--player", squad);
            root.EnableInClassList("hud__details--enemy", !squad);

            name.text = r.Name;
            healthValue.text = r.Shield > 0f
                ? GameText.Format("hud.details.health_shield", "{0:0} / {1:0}  +{2:0} shield", StatText.ShownHealth(r.Health), r.MaxHealth, r.Shield)
                : GameText.Format("hud.details.amount", "{0:0} / {1:0}", StatText.ShownHealth(r.Health), r.MaxHealth);
            health.Health(r.Health, r.Shield, r.MaxHealth, 0f);
            strainLabel.text = string.IsNullOrEmpty(r.StrainName) ? GameText.Get("hud.details.strain", "Strain") : r.StrainName;
            strainValue.text = GameText.Format("hud.details.amount", "{0:0} / {1:0}", r.Strain, r.MaxStrain);
            strain.Strain(r.Strain, r.MaxStrain);

            ShowWindup(m, r, clock);

            threats.Begin();
            foreach (var t in incoming) threats.Row(t.Attacker, Seconds(t.Left), t.Ability);
            threats.End();

            statuses.Begin();
            foreach (var id in r.Statuses)
            {
                if (StatusDisplay.IsHidden(id)) continue;
                StatusTimerInfo t;
                statuses.Row(UnitHudModel.StatusLabel(r, id), r.Timers.TryGetValue(id, out t) ? Seconds(t.ExpiresAt - clock) : null, m.StatusEffects(id), StatusDisplay.Get(id).Color);
            }
            statuses.End();

            // An enemy's passives, always (what it will do that no windup warns of), and anyone's always-on abilities (a
            // Makina's): they have no button.
            passives.Begin();
            if (!squad)
                foreach (var id in r.Passives)
                    if (!PassiveDisplay.IsHidden(id)) passives.Row(PassiveDisplay.NameOf(id), null, PassiveDisplay.DescriptionOf(id));
            foreach (var a in r.AlwaysOn) passives.Row(a.DisplayName, null, a.Description);
            passives.End();
        }

        private void ShowWindup(UnitHudModel m, UnitHudModel.UnitReadout r, float clock)
        {
            windup.Begin();
            if (r.Team != Team.Player && r.WindupName != null)
            {
                ActionDefinition def;
                m.Defs.TryGetValue(r.WindupId ?? "", out def);
                windup.Row(r.WindupName, Seconds(r.WindupEnd - clock), def != null ? def.Description : null);
                string kind = r.Charging ? "windup--charge" : r.WindupHeavy ? "windup--heavy" : r.Channeling ? "windup--channel" : "windup--light";
                if (kind != windupClass)
                {
                    if (windupClass != null) windup.Box.RemoveFromClassList(windupClass);
                    windupClass = kind;
                    windup.Box.AddToClassList(kind);
                }
            }
            windup.End();
        }

        private static string Seconds(float s) { return GameText.Format("hud.details.seconds", "{0:0.00}s", Mathf.Max(0f, s)); }

        /// <summary>Beside the cursor ('pointer', panel units), kept on the panel ('size'; its own size as last laid out).</summary>
        public void Place(Vector2 pointer, Vector2 size)
        {
            float w = root.resolvedStyle.width, h = root.resolvedStyle.height;
            if (float.IsNaN(w)) w = 0f;
            if (float.IsNaN(h)) h = 0f;
            root.style.translate = new Translate(Mathf.Clamp(pointer.x + 18f, 4f, Mathf.Max(4f, size.x - w - 4f)), Mathf.Clamp(pointer.y + 16f, 4f, Mathf.Max(4f, size.y - h - 4f)));
        }
    }
}
