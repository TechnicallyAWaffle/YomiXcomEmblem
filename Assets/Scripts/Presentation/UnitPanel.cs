using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// In the bottom left corner, beside the order panel, while a unit is up for orders: its icon (UnitDefinition.Icon, or its initials
    /// on a team-coloured tile until there is art) with its health, strain and important statuses (the status catalog's
    /// Important) above. Hovering the icon lists every Etching the unit has and what each does. UI Toolkit
    /// (Assets/UI/Orders/UnitPanel.uxml, instanced in the orders document under the ability popup).
    /// </summary>
    [DefaultExecutionOrder(50)]   // after the orders (PlayerOrdersUI.BottomReserved), before the HUD's log (ScreenRect)
    public class UnitPanel : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Orders = s.Orders;
            Context = s.Context;
        }

        public PlayerOrdersUI Orders;
        public BattleContext Context;
        [Tooltip("The orders UI document (Assets/UI/Orders/Orders.uxml), which holds this panel.")]
        public UIDocument Document;

        // The longest each important status has had left, per unit, so its bar can drain from full.
        private readonly Dictionary<string, float> longest = new Dictionary<string, float>();

        /// <summary>The width it takes at the side of the screen, gaps included (UnitPanel.uss): the order panel stays clear of it.</summary>
        public const float Room = 220f;

        /// <summary>Where the panel is on screen (GUI space; empty when hidden): the battle log and the tutorial keep clear of it.</summary>
        public static Rect ScreenRect { get; private set; }

        // ------------------------------------------------------------------ the document

        private VisualElement root, layer, panel, statuses, icon, etchings, etchingRows;
        private StatusTipStack etchingStatuses;
        private Label healthLabel, strainLabel, initials, nameLabel, etchingsTitle;
        private HudBar health, strain;
        private readonly List<Label> statusLabels = new List<Label>();
        private readonly List<HudBar> statusBars = new List<HudBar>();
        private readonly List<StatusEffect> important = new List<StatusEffect>();
        private UnitDefinition shownDef;
        private string shownEtchings;

        private bool Ready()
        {
            if (Document == null) return false;
            var r = Document.rootVisualElement;
            if (r == null) return false;
            if (r == root && panel != null) return true;
            root = r;
            layer = r.Q("unitPanelLayer");
            if (layer == null) return false;
            panel = layer.Q("unitPanel");
            statuses = layer.Q("statuses");
            healthLabel = layer.Q<Label>("healthLabel");
            strainLabel = layer.Q<Label>("strainLabel");
            health = layer.Q<HudBar>("health");
            strain = layer.Q<HudBar>("strain");
            icon = layer.Q("icon");
            initials = layer.Q<Label>("initials");
            nameLabel = layer.Q<Label>("name");
            etchings = layer.Q("etchings");
            etchingsTitle = layer.Q<Label>("etchingsTitle");
            etchingRows = layer.Q("etchingRows");
            etchingStatuses = layer.Q<StatusTipStack>("etchingStatuses");
            etchingStatuses.Beside(etchings);
            // The panel takes the pointer (a click on it is not a click in the battle: UiPointer); nothing else does.
            layer.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);
            panel.pickingMode = PickingMode.Position;
            healthLabel.enableRichText = true;
            nameLabel.enableRichText = true;
            statusLabels.Clear(); statusBars.Clear();
            shownDef = null; shownEtchings = null;
            UiPointer.Register(r.panel);
            return true;
        }

        private void LateUpdate()
        {
            if (!Ready()) { ScreenRect = new Rect(); return; }
            var unit = Orders != null && !UiModal.Open && !UiDeclutter.On ? Orders.OrderingUnit : null;
            var sim = Orders != null ? Orders.Sim : null;
            UiSpace.Show(panel, unit != null && sim != null);
            if (unit == null || sim == null) { UiSpace.Show(etchings, false); etchingStatuses.Show(null); ScreenRect = new Rect(); return; }

            ShowStatuses(unit, sim);
            float shield = unit.ShieldTotal();
            healthLabel.text = string.Format("Health  {0:0} / {1:0}", unit.Health, unit.MaxHealth) + (shield > 0f ? string.Format("  <color=#5AA6FF>+{0:0} shield</color>", shield) : "");
            health.Health(unit.Health, shield, unit.MaxHealth, unit.Team == Team.Player ? TemperanceDisplay.ExecuteThreshold : 0f);   // the shield as the bar's blue stretch
            strainLabel.text = string.Format("{2}  {0:0} / {1:0}", unit.Strain, unit.MaxStrain, string.IsNullOrEmpty(unit.StrainName) ? "Strain" : unit.StrainName);
            strain.Strain(unit.Strain, unit.MaxStrain);
            ShowIcon(unit);
            nameLabel.text = unit.DisplayName + "\n<size=11>" + EtchingCount(unit) + "</size>";

            ScreenRect = UiSpace.ToGui(root, panel.worldBound);
            Vector2 at;
            bool hover = UiSpace.Pointer(root, out at, true) && icon.worldBound.Contains(at);
            UiSpace.Show(etchings, hover);
            if (hover) ShowEtchings(unit);
            else etchingStatuses.Show(null);
        }

        /// <summary>The important statuses, a labelled bar each (draining while timed).</summary>
        private void ShowStatuses(Unit unit, BattleSimulation sim)
        {
            important.Clear();
            foreach (var s in unit.Statuses) if (!StatusDisplay.IsHidden(s.Id) && StatusDisplay.Get(s.Id).Important) important.Add(s);
            while (statusLabels.Count < important.Count)
            {
                var l = new Label { pickingMode = PickingMode.Ignore };
                l.AddToClassList("unit-panel__label");
                var b = new HudBar();
                b.AddToClassList("unit-panel__bar");
                statuses.Add(l);
                statuses.Add(b);
                statusLabels.Add(l);
                statusBars.Add(b);
            }
            for (int i = 0; i < statusLabels.Count; i++)
            {
                bool on = i < important.Count;
                UiSpace.Show(statusLabels[i], on);
                UiSpace.Show(statusBars[i], on);
                if (!on) continue;
                var s = important[i];
                bool timed = s.ExpiresAt < BattleSimulation.UntimedStatus;
                float left = timed ? Mathf.Max(0f, s.ExpiresAt - sim.Now) : 0f;
                statusLabels[i].text = StatusDisplay.NameOf(s.Id) + (timed ? string.Format("  {0:0.00}s", left) : "");
                statusBars[i].Fill(timed ? Fill(unit.Id + "/" + s.Id, left) : 1f);
                statusBars[i].FillColor(StatusDisplay.Get(s.Id).Color);   // the status's own colour
            }
        }

        private float Fill(string key, float left)
        {
            float most;
            if (!longest.TryGetValue(key, out most) || left > most + 1e-3f) longest[key] = most = left;   // refreshed or new: full again
            return most > 0f ? left / most : 0f;
        }

        private void ShowIcon(Unit unit)
        {
            var def = DefinitionOf(unit);
            initials.text = Initials(unit.DisplayName);
            if (def == shownDef && shownDef != null) return;
            shownDef = def;
            bool art = def != null && def.Icon != null;
            icon.EnableInClassList("unit-panel__icon--art", art);
            icon.style.backgroundImage = art ? Background.FromTexture2D(def.Icon) : new StyleBackground(StyleKeyword.Null);
        }

        /// <summary>What stands in for a picture there is none of: "Phantom Strike" is PS, "Tank" TA.</summary>
        public static string Initials(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            var words = name.Split(new[] { ' ', '-' }, System.StringSplitOptions.RemoveEmptyEntries);
            return words.Length >= 2 ? (words[0].Substring(0, 1) + words[1].Substring(0, 1)).ToUpper() : name.Substring(0, Mathf.Min(2, name.Length)).ToUpper();
        }

        private static string EtchingCount(Unit unit)
        {
            int n = unit.Etchings != null ? unit.Etchings.Count : 0;
            return n == 0 ? "no Etchings" : string.Format("{0} Etching{1} (hover the icon)", n, n == 1 ? "" : "s");
        }

        private UnitDefinition DefinitionOf(Unit unit)
        {
            if (Context == null || Context.Placements == null) return null;
            foreach (var p in Context.Placements) if (p.View != null && p.View.UnitId == unit.Id) return p.Definition;
            return null;
        }

        /// <summary>The popup beside the icon: every Etching, its effect, and the ability it is on (if one).</summary>
        private void ShowEtchings(Unit unit)
        {
            var rows = new List<KeyValuePair<string, string>>();
            var scorched = new List<bool>();   // per row: taken by Mindscorching Kinesion (shown in red)
            if (unit.Etchings != null)
                foreach (var s in EtchingStacks.Of(unit.Etchings))   // copies of one Etching: listed once, "x2"
                {
                    var n = s.Key;
                    string on = null;
                    if (!string.IsNullOrEmpty(n.ActionId)) { var a = unit.KnownActions().FirstOrDefault(x => x.Id == n.ActionId); on = a != null ? CampaignScreens.PairName(a) : n.ActionId; }
                    rows.Add(new KeyValuePair<string, string>(n.Name + EtchingStacks.Times(s.Value) + (on != null ? "  on " + on : ""), EtchingRichText.Of(n.Description, unit)));
                    scorched.Add(n.Scorched);
                }
            string stamp = unit.Id + "|" + string.Join("|", rows.Select((r, i) => r.Key + (scorched[i] ? "#" : "")).ToArray());
            if (stamp != shownEtchings)
            {
                shownEtchings = stamp;
                etchingsTitle.text = unit.DisplayName + ": Etchings";
                etchingRows.Clear();
                if (rows.Count == 0) Line("None yet.", "unit-panel__etching-text");
                for (int i = 0; i < rows.Count; i++)
                {
                    var name = Line(rows[i].Key, "unit-panel__etching-name");
                    var text = Line(rows[i].Value, "unit-panel__etching-text");
                    name.EnableInClassList("unit-panel__etching--scorched", scorched[i]);
                    text.EnableInClassList("unit-panel__etching--scorched", scorched[i]);
                }
                // What the statuses they name do, beside the list (StatusTipStack).
                etchingStatuses.Show(StatusRichText.PopupIds(rows.Select(r => r.Value)));
            }
            else if (!etchingStatuses.Showing) etchingStatuses.Show(StatusRichText.PopupIds(rows.Select(r => r.Value)));
            // Beside the panel and above the order panel (which is drawn over it), kept on screen.
            var pb = panel.worldBound;
            float h = etchings.resolvedStyle.height, screenH = UiSpace.Size(root).y;
            if (float.IsNaN(h)) h = 0f;
            float bottom = Mathf.Min(pb.yMax, screenH - (PlayerOrdersUI.BottomReserved + 6f) * UiSpace.GuiToPanel(root));
            etchings.style.left = pb.xMax + 6f;
            etchings.style.top = Mathf.Clamp(bottom - h, 4f, Mathf.Max(4f, screenH - h - 4f));
        }

        private Label Line(string text, string cls)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            etchingRows.Add(l);
            return l;
        }
    }
}
