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
    /// Important) above. Hovering the icon opens the unit's Etchings beside it, a tile each (EtchingTile); they stay open
    /// while the cursor is on them, and hovering one shows its stats beside it (EtchingTipView). UI Toolkit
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

        private VisualElement root, layer, panel, statuses, icon, etchings, etchingTiles;
        private EtchingFxLayer etchingFx;
        private StatusTipStack etchingSide;
        private Held sideOf;   // the tile it is up for
        private UiSpace.SteadySize etchingsSize;
        private Label healthLabel, strainLabel, initials, nameLabel, etchingsTitle;
        private HudBar health, strain;
        private readonly List<Label> statusLabels = new List<Label>();
        private readonly List<HudBar> statusBars = new List<HudBar>();
        private readonly List<StatusEffect> important = new List<StatusEffect>();
        private UnitDefinition shownDef;
        private string shownEtchings;

        /// <summary>One tile of the Etchings: what it is, and the abilities it is on.</summary>
        private class Held { public EtchingNote Note; public int Count; public readonly List<ActionDefinition> On = new List<ActionDefinition>(); public VisualElement Tile; }
        private readonly List<Held> held = new List<Held>();
        private bool etchingsOpen;
        private float etchingsLeftAt;   // when the cursor was last on the icon or the tiles
        private const float LeaveGrace = 0.2f, EtchingsGap = 6f;   // the time to cross the gap between them; the gap
        private const int ManyEtchings = 12;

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
            etchingTiles = layer.Q("etchingTiles");
            etchingFx = layer.Q<EtchingFxLayer>("etchingFx");
            etchingSide = layer.Q<StatusTipStack>("etchingSide");
            etchingTiles.Clear();
            held.Clear();
            sideOf = null;
            etchingsOpen = false;
            // The panel and the Etchings take the pointer (a click on them is not a click in the battle: UiPointer); nothing else does.
            layer.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);
            panel.pickingMode = etchings.pickingMode = PickingMode.Position;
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
            if (unit == null || sim == null) { CloseEtchings(); ScreenRect = new Rect(); return; }

            ShowStatuses(unit, sim);
            float shield = unit.ShieldTotal();
            healthLabel.text = GameText.Format("unit_panel.health", "Health  {0:0} / {1:0}", StatText.ShownHealth(unit.Health), unit.MaxHealth) + (shield > 0f ? GameText.Format("unit_panel.shield", "  <color=#5AA6FF>+{0:0} shield</color>", shield) : "");
            health.Health(unit.Health, shield, unit.MaxHealth, unit.Team == Team.Player ? TemperanceDisplay.ExecuteThreshold : 0f);   // the shield as the bar's blue stretch
            strainLabel.text = GameText.Format("unit_panel.strain", "{2}  {0:0} / {1:0}", unit.Strain, unit.MaxStrain, string.IsNullOrEmpty(unit.StrainName) ? GameText.Get("unit_panel.strain_name", "Strain") : unit.StrainName);
            strain.Strain(unit.Strain, unit.MaxStrain);
            ShowIcon(unit);
            nameLabel.text = unit.DisplayName + "\n<size=11>" + EtchingCount(unit) + "</size>";

            ScreenRect = UiSpace.ToGui(root, panel.worldBound);
            Vector2 at;
            bool pointer = UiSpace.Pointer(root, out at, true);
            if (pointer && (icon.worldBound.Contains(at) || (etchingsOpen && etchings.worldBound.Contains(at))))
            {
                etchingsOpen = true;
                etchingsLeftAt = Time.realtimeSinceStartup;
            }
            if (!etchingsOpen || Time.realtimeSinceStartup - etchingsLeftAt > LeaveGrace) { CloseEtchings(); return; }
            UiSpace.Show(etchings, true);
            ShowEtchings(unit);
            ShowEtchingStats(unit, pointer ? held.Find(h => h.Tile.worldBound.Contains(at)) : null);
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
            return n == 0 ? GameText.Get("unit_panel.no_etchings", "no Etchings") : n == 1 ? GameText.Get("unit_panel.one_etching", "1 Etching (hover the icon)")
                 : GameText.Format("unit_panel.etchings", "{0} Etchings (hover the icon)", n);
        }

        private UnitDefinition DefinitionOf(Unit unit)
        {
            if (Context == null || Context.Placements == null) return null;
            foreach (var p in Context.Placements) if (p.View != null && p.View.UnitId == unit.Id) return p.Definition;
            return null;
        }

        private void CloseEtchings()
        {
            if (!etchingsOpen && etchings.ClassListContains("hidden")) return;
            etchingsOpen = false;
            UiSpace.Show(etchings, false);
            ShowEtchingStats(null, null);
            etchingFx.Stop();
        }

        /// <summary>The tiles beside the icon: every Etching, copies of one once ("x2"), a pair's two abilities on one tile.</summary>
        private void ShowEtchings(Unit unit)
        {
            string stamp = unit.Id + "|" + (unit.Etchings == null ? "" : string.Join("|", unit.Etchings.Select(n => n.Name + ":" + n.ActionId + (n.Scorched ? "#" : "")).ToArray()));
            if (stamp != shownEtchings)
            {
                shownEtchings = stamp;
                etchingsTitle.text = GameText.Format("unit_panel.etchings_title", "{0}: Etchings", unit.DisplayName);
                etchingTiles.Clear();
                held.Clear();
                foreach (var s in EtchingStacks.Of(unit.Etchings))
                {
                    var n = s.Key;
                    var on = unit.KnownActions().FirstOrDefault(a => a.Id == n.ActionId);
                    var pair = n.Definition != null && n.Definition.Scope == EtchingScope.TwoAbilities ? held.Find(h => h.Note.Slot == n.Slot) : null;
                    if (pair != null) { if (on != null) pair.On.Add(on); continue; }
                    var tile = new EtchingTile(n.Definition, n.Name, EtchingStacks.Times(s.Value).Trim());
                    tile.EnableInClassList("etching-tile--scorched", n.Scorched);
                    if (n.Definition != null) etchingFx.Attach(tile, n.Definition.Category);
                    etchingTiles.Add(tile);
                    var entry = new Held { Note = n, Count = s.Value, Tile = tile };
                    if (on != null) entry.On.Add(on);
                    held.Add(entry);
                }
                if (held.Count == 0) etchingTiles.Add(new Label(GameText.Get("unit_panel.etchings_none", "None yet.")) { pickingMode = PickingMode.Ignore });
                etchings.EnableInClassList("unit-panel__etchings--many", held.Count > ManyEtchings);
            }
            // Beside the panel and above the order panel (which is drawn over it), kept on screen.
            var pb = panel.worldBound;
            float w = etchings.resolvedStyle.width, h = etchings.resolvedStyle.height, screenH = UiSpace.Size(root).y;
            if (float.IsNaN(w) || float.IsNaN(h)) return;   // not laid out yet
            h = etchingsSize.Of(etchings, w, h).y;
            float bottom = Mathf.Min(pb.yMax, screenH - (PlayerOrdersUI.BottomReserved + 6f) * UiSpace.GuiToPanel(root));
            Place(etchings, pb.xMax + EtchingsGap, Mathf.Clamp(bottom - h, 4f, Mathf.Max(4f, screenH - h - 4f)));
        }

        /// <summary>The stats of the Etching under the cursor (null: none), beside its tile.</summary>
        private void ShowEtchingStats(Unit unit, Held on)
        {
            if (on == sideOf) return;
            sideOf = on;
            etchingSide.Beside(on != null ? on.Tile : null);
            etchingSide.Show(on != null ? EtchingTipView.Stats(on.Note.Definition, EtchingRichText.Of(on.Note.Description, unit), on.On, null, on.Note.Scorched, true) : null);
        }

        private static void Place(VisualElement e, float x, float y)
        {
            var at = UiSpace.Snap(e, new Vector2(x, y));
            e.style.left = at.x;
            e.style.top = at.y;
        }
    }
}
