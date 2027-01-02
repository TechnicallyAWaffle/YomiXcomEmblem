using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The player's units down the left side for the whole battle (BattleHUD.Model's Squad: the squad, then its Makina), a
    /// section each: its icon, health, strain and statuses, and over the section what it is winding up. The one giving orders
    /// is framed. Hovering an icon opens that unit's Etchings beside it, a tile each (EtchingTile); they stay open while the
    /// cursor is on them, and hovering one shows its stats beside it (EtchingTipView). It shows the HUD's readouts, so it
    /// follows playback as the nameplates do. UI Toolkit (Assets/UI/Orders/UnitPanel.uxml, instanced in the orders document
    /// under the ability popup; a section is built here).
    /// </summary>
    [DefaultExecutionOrder(50)]   // after the orders (the order panel's size), before the tutorial reads where this is (ScreenRect)
    public class UnitPanel : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Orders = s.Orders;
            hud = s.Hud;
            director = s.Director;
        }

        public PlayerOrdersUI Orders;
        private BattleHUD hud;
        private PlaybackDirector director;
        [Tooltip("The orders UI document (Assets/UI/Orders/Orders.uxml), which holds this panel.")]
        public UIDocument Document;

        /// <summary>The width it takes at the side of the screen, gaps included (UnitPanel.uss): the order panel stays clear of it.</summary>
        public const float Room = 220f;

        /// <summary>Where the list is on screen (GUI space; empty when hidden): the tutorial keeps clear of it.</summary>
        public static Rect ScreenRect { get; private set; }

        // ------------------------------------------------------------------ a unit's section

        private class Section
        {
            public readonly VisualElement Root = Part(null, "unit-section");
            public readonly UnitIcon Icon = new UnitIcon();
            public UnitHudModel.UnitReadout Unit;
            private readonly WindupBar windup = new WindupBar();
            private readonly Label name, healthLabel, strainLabel;
            private readonly HudBar health = new HudBar(), strain = new HudBar();
            private readonly StatusList statuses = new StatusList();

            public Section()
            {
                Root.pickingMode = PickingMode.Position;   // a click on it is not a click in the battle (UiPointer)
                Root.Add(windup);
                var who = Part(Root, "unit-section__who");
                Icon.AddToClassList("unit-section__icon");
                who.Add(Icon);
                var stats = Part(who, "unit-section__stats");
                name = Text(stats, "unit-section__name");
                healthLabel = Text(stats, "unit-section__label");
                health.AddToClassList("unit-section__health");
                stats.Add(health);
                strainLabel = Text(stats, "unit-section__label");
                strain.AddToClassList("unit-section__strain");
                stats.Add(strain);
                Root.Add(statuses);
            }

            public void Show(UnitHudModel m, UnitHudModel.UnitReadout r, float clock, bool ordering)
            {
                Unit = r;
                Root.EnableInClassList("unit-section--ordering", ordering);
                Root.EnableInClassList("unit-section--down", r.Dead);
                windup.Show(r, clock);
                Icon.Show(r.Source.Definition != null ? r.Source.Definition.Icon : null, r.Name, r.Source.Team);
                name.text = r.Dead ? GameText.Format("hud.unit.down", "{0} (down)", r.Name) : r.Name;
                float shield = r.Dead ? 0f : r.Shield;
                healthLabel.text = GameText.Format("unit_panel.health", "Health  {0:0} / {1:0}", StatText.ShownHealth(r.Health), r.MaxHealth) + (shield > 0f ? GameText.Format("unit_panel.shield", "  <color=#5AA6FF>+{0:0} shield</color>", shield) : "");
                health.Health(r.Health, shield, r.MaxHealth, r.Dead ? 0f : TemperanceDisplay.ExecuteThreshold, m.UnravelsAt(r));
                strainLabel.text = GameText.Format("unit_panel.strain", "{2}  {0:0} / {1:0}", r.Strain, r.MaxStrain, string.IsNullOrEmpty(r.StrainName) ? GameText.Get("unit_panel.strain_name", "Strain") : r.StrainName);
                strain.Strain(r.Strain, r.MaxStrain, !r.Dead);
                statuses.Show(r, clock);
            }
        }

        private static VisualElement Part(VisualElement into, string cls)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.AddToClassList(cls);
            if (into != null) into.Add(e);
            return e;
        }

        private static Label Text(VisualElement into, string cls)
        {
            var l = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            l.AddToClassList(cls);
            into.Add(l);
            return l;
        }

        // ------------------------------------------------------------------ the document

        private VisualElement root, layer, list, etchings, etchingTiles;
        private readonly List<Section> sections = new List<Section>();
        private EtchingFxLayer etchingFx;
        private StatusTipStack etchingSide;
        private Held sideOf;   // the tile it is up for
        private UiSpace.SteadySize etchingsSize;
        private Label etchingsTitle;
        private string shownEtchings;

        /// <summary>One tile of the Etchings: what it is, and the abilities it is on.</summary>
        private class Held { public EtchingNote Note; public int Count; public readonly List<ActionDefinition> On = new List<ActionDefinition>(); public VisualElement Tile; }
        private readonly List<Held> held = new List<Held>();
        private Section open;            // whose Etchings are up
        private float etchingsLeftAt;   // when the cursor was last on the icon or the tiles
        private const float LeaveGrace = 0.2f, EtchingsGap = 6f;   // the time to cross the gap between them; the gap
        private const int ManyEtchings = 12;

        private bool Ready()
        {
            if (Document == null) return false;
            var r = Document.rootVisualElement;
            if (r == null) return false;
            if (r == root && list != null) return true;
            root = r;
            layer = r.Q("unitPanelLayer");
            if (layer == null) return false;
            list = layer.Q("unitList");
            etchings = layer.Q("etchings");
            etchingsTitle = layer.Q<Label>("etchingsTitle");
            etchingTiles = layer.Q("etchingTiles");
            etchingFx = layer.Q<EtchingFxLayer>("etchingFx");
            etchingSide = layer.Q<StatusTipStack>("etchingSide");
            list.Clear();
            sections.Clear();
            etchingTiles.Clear();
            held.Clear();
            sideOf = null;
            open = null;
            // The sections and the Etchings take the pointer (a click on them is not a click in the battle: UiPointer); nothing else does.
            layer.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);
            etchings.pickingMode = PickingMode.Position;
            shownEtchings = null;
            UiPointer.Register(r.panel);
            return true;
        }

        private void LateUpdate()
        {
            if (!Ready()) { ScreenRect = new Rect(); return; }
            bool up = hud != null && director != null && director.Timeline != null && !UiModal.Open && !UiDeclutter.On;
            UiSpace.Show(list, up);
            if (!up) { CloseEtchings(); ScreenRect = new Rect(); return; }

            var ordering = Orders != null ? Orders.OrderingUnit : null;
            int n = 0;
            foreach (var r in hud.Model.Squad)
            {
                if (r.Dead && r.Makina) continue;   // a broken Makina goes, as its nameplate does
                if (n == sections.Count) { var s = new Section(); list.Add(s.Root); sections.Add(s); }
                sections[n++].Show(hud.Model, r, director.PlaybackClock, ordering != null && ordering.Id == r.Id);
            }
            for (int i = 0; i < sections.Count; i++) UiSpace.Show(sections[i].Root, i < n);
            ScreenRect = n > 0 ? UiSpace.ToGui(root, list.worldBound) : new Rect();

            Vector2 at;
            bool pointer = UiSpace.Pointer(root, out at, true);
            var over = pointer ? sections.Find(s => !s.Root.ClassListContains("hidden") && s.Icon.worldBound.Contains(at)) : null;
            if (over != null) open = over;
            if (over != null || (open != null && pointer && etchings.worldBound.Contains(at))) etchingsLeftAt = Time.realtimeSinceStartup;
            if (open == null || open.Root.ClassListContains("hidden") || Time.realtimeSinceStartup - etchingsLeftAt > LeaveGrace) { CloseEtchings(); return; }
            UiSpace.Show(etchings, true);
            ShowEtchings(open.Unit.Source);
            ShowEtchingStats(open.Unit.Source, pointer ? held.Find(h => h.Tile.worldBound.Contains(at)) : null);
        }

        private void CloseEtchings()
        {
            open = null;
            if (etchings.ClassListContains("hidden")) return;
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
            // Beside the icon, kept on screen above the order panel (which is drawn over it).
            var at = open.Root.worldBound;
            float w = etchings.resolvedStyle.width, h = etchings.resolvedStyle.height;
            if (float.IsNaN(w) || float.IsNaN(h)) return;   // not laid out yet
            h = etchingsSize.Of(etchings, w, h).y;
            float lowest = UiSpace.Size(root).y - (PlayerOrdersUI.BottomReserved + 6f) * UiSpace.GuiToPanel(root) - h;
            Place(etchings, at.xMax + EtchingsGap, Mathf.Clamp(at.yMin, 4f, Mathf.Max(4f, lowest)));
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
