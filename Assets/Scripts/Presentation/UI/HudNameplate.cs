using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// One unit's nameplate in the battle HUD (UI Toolkit, Assets/UI/Hud/Nameplate.uxml), at the unit's place on screen:
    /// above it the Schemas it holds as banners, its statuses (StatusIcons), the tactical view's act order, its name and the
    /// windup it is in (WindupBar); below, its health and strain. Its name and what it is doing only come up while it is
    /// hovered. An enemy's bars only come up once it has been damaged, while it is hovered, or while the ability being aimed
    /// would change them. State is classes (np--player, np--dead, np--hovered,
    /// np--bars), styled in BattleHud.uss; code sets text, place, fills and data colours.
    /// </summary>
    public class HudNameplate
    {
        public readonly VisualElement Root;
        private readonly Label rank, name, activity;
        private readonly VisualElement schemas;
        private readonly WindupBar windup;
        private readonly StatusIcons statuses;
        private readonly List<SchemaBanner> banners = new List<SchemaBanner>();
        private readonly VisualElement slash;   // through the damage its Block would stop
        private readonly Label guarded;
        private readonly HudBar health, strain;
        private string teamClass;

        public HudNameplate(VisualTreeAsset template)
        {
            Root = template.Instantiate();
            Root.AddToClassList("np");
            Root.pickingMode = PickingMode.Ignore;
            rank = Root.Q<Label>("rank");
            name = Root.Q<Label>("name");
            activity = Root.Q<Label>("activity");
            windup = Root.Q<WindupBar>("windup");
            health = Root.Q<HudBar>("health");
            strain = Root.Q<HudBar>("strain");
            schemas = Root.Q("schemas");
            statuses = Root.Q<StatusIcons>("statuses");
            slash = new VisualElement();
            slash.AddToClassList("np__slash");
            health.Add(slash);
            guarded = new Label();
            guarded.AddToClassList("np__guarded");
            health.Add(guarded);
            Root.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);
        }

        public bool Shown
        {
            set { Root.EnableInClassList("hidden", !value); }
        }

        /// <summary>Outline its strain bar, pulsing (the tutorial pointing at it), or not.</summary>
        private void HighlightStrain(bool on)
        {
            strain.EnableInClassList("np__strain--highlight", on);
            strain.EnableInClassList("np__strain--pulse-on", on && Mathf.Repeat(Time.unscaledTime, 1f) < 0.5f);
        }

        /// <summary>Put its bars' top centre at 'at' (panel units).</summary>
        public void Place(Vector2 at)
        {
            Root.style.translate = new Translate(at.x, at.y);
        }

        /// <summary>What a nameplate shows besides the unit's readout.</summary>
        public struct Extras
        {
            public bool Hovered;          // its name and what it is doing are up, and an enemy's bars
            public bool Strain;           // the tutorial points at its strain bar: outlined and pulsing, the bars up for it
            public int ActRank;           // above 0: the tactical view's act order
            public bool Declutter;        // Alt: only the bars
            public float ExecuteAt;       // the share of its health it is executed at (the squad: Temperance's threshold; the last enemy: the squad's own execution); 0: no divider
            public float UnravelsAt;      // the share of its health the UNMAKE on it Unravels it at; 0: no divider
            public HitForecast Forecast;  // what the ability being aimed would do to it: those stretches of its bars pulse
            public float ForecastAge;     // real seconds it has been up
        }

        /// <summary>Show 'r' as of 'clock' (the playback clock).</summary>
        public void Show(UnitHudModel.UnitReadout r, float clock, Extras x)
        {
            var forecast = r.Dead ? null : x.Forecast;
            SetTeam(r.Team == Team.Player ? "np--player" : r.Team == Team.Enemy ? "np--enemy" : "np--rogue");
            Root.EnableInClassList("np--dead", r.Dead);
            Root.EnableInClassList("np--declutter", x.Declutter);
            Root.EnableInClassList("np--hovered", x.Hovered);
            Root.EnableInClassList("np--bars", x.Hovered || r.Team != Team.Enemy || r.Damaged || x.Strain || forecast != null);

            rank.EnableInClassList("hidden", x.ActRank <= 0 || r.Dead);
            if (x.ActRank > 0) rank.text = x.ActRank.ToString();
            name.text = r.Dead ? GameText.Format("hud.unit.down", "{0} (down)", r.Name) : r.Name;
            bool winding = windup.Show(r, clock);
            string shownActivity = winding || r.Dead ? "" : UnitHudModel.ShownActivity(r);
            activity.text = shownActivity;
            activity.EnableInClassList("hidden", shownActivity.Length == 0);

            float lose = ShowGuarded(r, forecast, x.ForecastAge);
            health.Health(r.Health, r.Dead ? 0f : r.Shield, r.MaxHealth, !r.Dead ? x.ExecuteAt : 0f, x.UnravelsAt, lose, forecast != null ? forecast.Shielded : 0f);
            strain.Strain(r.Strain, r.MaxStrain, !r.Dead, forecast != null ? forecast.Strain : 0f);
            HighlightStrain(x.Strain);
            statuses.Show(r, clock);
            ShowSchemas(r);
        }

        private void ShowSchemas(UnitHudModel.UnitReadout r)
        {
            int n = r.Dead ? 0 : r.Schemas.Count;
            schemas.EnableInClassList("hidden", n == 0);
            while (banners.Count < n) { var b = new SchemaBanner(); schemas.Add(b); banners.Add(b); }
            for (int i = 0; i < banners.Count; i++) banners[i].Show(i < n ? r.Schemas[i] : null);
        }

        /// <summary>The Schema's banner at 'at' (on the panel), or null.</summary>
        public SchemaBanner BannerAt(Vector2 at)
        {
            if (Root.ClassListContains("hidden") || Root.ClassListContains("np--declutter")) return null;
            foreach (var b in banners) if (b.Schema != null && b.worldBound.Contains(at)) return b;
            return null;
        }

        /// <summary>Its health bar, on the panel (empty while its bars are down).</summary>
        public Rect Bars { get { return health.worldBound; } }

        private const float SlashAt = 0.25f, SlashSeconds = 0.12f, SlashFade = 0.35f, GuardedSeconds = 0.9f, GuardedFade = 0.3f;

        /// <summary>
        /// The health 'f' would cost it (below 0: give it) as the bar shows it now. What its Block would stop is in it for
        /// SlashAt; then a slash cuts through that part, "Guarded!" comes up for a moment, and only what gets through is left.
        /// </summary>
        private float ShowGuarded(UnitHudModel.UnitReadout r, HitForecast f, float age)
        {
            bool blocks = f != null && f.Blocked > 0.5f;
            float cut = age - SlashAt;
            bool slashing = blocks && cut >= 0f && cut < SlashSeconds + SlashFade, word = blocks && cut >= 0f && cut < GuardedSeconds;
            slash.EnableInClassList("hidden", !slashing);
            guarded.EnableInClassList("hidden", !word);
            if (f == null) return 0f;
            if (slashing)
            {
                float scale = Mathf.Max(1f, Mathf.Max(r.MaxHealth, r.Health + r.Shield));
                float right = r.Health - f.Damage, left = Mathf.Max(0f, right - f.Blocked);
                slash.style.left = Length.Percent(Mathf.Clamp01((left + Mathf.Max(left, right)) * 0.5f / scale) * 100f);
                slash.style.scale = new Scale(new Vector3(Mathf.Clamp01(cut / SlashSeconds), 1f, 1f));   // per frame: it is drawn across
                slash.style.opacity = 1f - Mathf.Clamp01((cut - SlashSeconds) / SlashFade);
            }
            if (word)
            {
                guarded.text = GameText.Get("hud.forecast.guarded", "Guarded!");
                guarded.style.opacity = Mathf.Clamp01((GuardedSeconds - cut) / GuardedFade);
            }
            return f.Damage + (blocks && cut < 0f ? f.Blocked : 0f) - f.Healed;
        }

        private void SetTeam(string cls)
        {
            if (cls == teamClass) return;
            if (teamClass != null) Root.RemoveFromClassList(teamClass);
            teamClass = cls;
            Root.AddToClassList(cls);
        }
    }
}
