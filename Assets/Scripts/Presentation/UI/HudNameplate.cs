using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// One unit's nameplate in the battle HUD (UI Toolkit, Assets/UI/Hud/Nameplate.uxml), at the unit's place on screen:
    /// above its bars the Schemas it holds as banners, the tactical view's act order, its name and what it is doing, or the windup it is in (name, time
    /// left, a bar filling to the moment it lands, an icon for an attack's reach); below them its important statuses as
    /// duration bars and its lasting statuses. State is classes (np--player, np--dead,
    /// windup--heavy...), styled in BattleHud.uss; code sets text, place, fills and data colours.
    /// </summary>
    public class HudNameplate
    {
        public readonly VisualElement Root;
        private readonly Label rank, name, activity, windupLabel, statuses;
        private readonly VisualElement windup, windupIcon, important, schemas;
        private readonly List<SchemaBanner> banners = new List<SchemaBanner>();
        private readonly VisualElement slash;   // through the damage its Block would stop
        private readonly Label guarded;
        private readonly HudBar windupBar, health, strain;
        private readonly List<HudBar> importantBars = new List<HudBar>();
        private string teamClass, windupClass, iconKind;
        private readonly List<string> shownStatuses = new List<string>();

        public HudNameplate(VisualTreeAsset template)
        {
            Root = template.Instantiate();
            Root.AddToClassList("np");
            Root.pickingMode = PickingMode.Ignore;
            rank = Root.Q<Label>("rank");
            name = Root.Q<Label>("name");
            activity = Root.Q<Label>("activity");
            windup = Root.Q("windup");
            windupLabel = Root.Q<Label>("windupLabel");
            windupIcon = Root.Q("windupIcon");
            windupBar = Root.Q<HudBar>("windupBar");
            health = Root.Q<HudBar>("health");
            strain = Root.Q<HudBar>("strain");
            important = Root.Q("important");
            schemas = Root.Q("schemas");
            statuses = Root.Q<Label>("statuses");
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
        public void HighlightStrain(bool on)
        {
            strain.EnableInClassList("np__strain--highlight", on);
            strain.EnableInClassList("np__strain--pulse-on", on && Mathf.Repeat(Time.unscaledTime, 1f) < 0.5f);
        }

        /// <summary>Put its bars' top centre at 'at' (panel units).</summary>
        public void Place(Vector2 at)
        {
            Root.style.translate = new Translate(at.x, at.y);
        }

        /// <summary>
        /// Show 'r' as of 'clock' (the playback clock). 'actRank' &gt; 0: the tactical view's act order. 'declutter' (Alt):
        /// only the windup, health, strain and important-status bars. 'executeAt': the share of its health it is executed at
        /// (the squad: Temperance's threshold; the last enemy: the squad's own execution); 0: no divider. 'forecast': what the
        /// ability being aimed would do to it, up for 'forecastAge' real seconds: those stretches of its bars pulse.
        /// </summary>
        public void Show(UnitHudModel.UnitReadout r, float clock, int actRank, bool declutter, float executeAt, HitForecast forecast = null, float forecastAge = 0f)
        {
            SetTeam(r.Team == Team.Player ? "np--player" : r.Team == Team.Enemy ? "np--enemy" : "np--rogue");
            Root.EnableInClassList("np--dead", r.Dead);
            Root.EnableInClassList("np--declutter", declutter);

            rank.EnableInClassList("hidden", actRank <= 0 || r.Dead);
            if (actRank > 0) rank.text = actRank.ToString();
            name.text = r.Dead ? GameText.Format("hud.unit.down", "{0} (down)", r.Name) : r.Name;

            bool winding = !r.Dead && r.WindupName != null;
            windup.EnableInClassList("hidden", !winding);
            string shownActivity = winding || r.Dead ? "" : UnitHudModel.ShownActivity(r);
            activity.text = shownActivity;
            activity.EnableInClassList("hidden", shownActivity.Length == 0);
            if (winding) ShowWindup(r, clock);

            if (r.Dead) forecast = null;
            float lose = ShowGuarded(r, forecast, forecastAge);
            health.Health(r.Health, r.Dead ? 0f : r.Shield, r.MaxHealth, !r.Dead ? executeAt : 0f, lose, forecast != null ? forecast.Shielded : 0f);
            strain.Strain(r.Strain, r.MaxStrain, !r.Dead, forecast != null ? forecast.Strain : 0f);
            ShowImportant(r, clock);
            ShowSchemas(r);

            shownStatuses.Clear();
            if (!r.Dead)
                foreach (var s in r.Statuses)
                    if (!StatusDisplay.IsHidden(s) && !r.Timers.ContainsKey(s)) shownStatuses.Add(UnitHudModel.StatusLabel(r, s));
            statuses.text = string.Join(" · ", shownStatuses);
            statuses.EnableInClassList("hidden", shownStatuses.Count == 0);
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

        /// <summary>Its health bar, on the panel.</summary>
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

        /// <summary>
        /// The windup: a Light one a slim blue bar, a Heavy one (it will break windups) bigger and bold with a pulsing frame,
        /// a charge building to full, a channel draining as it runs out (one that ends in a Heavy hit looks and
        /// fills like a Heavy windup). Both blink for the last 20% so an incoming hit is
        /// easy to spot.
        /// </summary>
        private void ShowWindup(UnitHudModel.UnitReadout r, float clock)
        {
            float left = Mathf.Max(0f, r.WindupEnd - clock);
            float fill = r.WindupFull > 0f ? Mathf.Clamp01(1f - left / r.WindupFull) : 1f;
            bool heavy = r.WindupHeavy && !r.Charging, channel = r.Channeling && !heavy;
            string kind = heavy ? "windup--heavy" : channel ? "windup--channel" : r.Charging ? "windup--charge" : "windup--light";
            if (kind != windupClass)
            {
                if (windupClass != null) windup.RemoveFromClassList(windupClass);
                windupClass = kind;
                windup.AddToClassList(kind);
            }
            bool flash = !channel && fill > 0.8f && Mathf.Repeat(Time.unscaledTime * 8f, 1f) < 0.5f;
            windup.EnableInClassList("windup--flash", flash);
            windup.EnableInClassList("windup--pulse", heavy && Mathf.Sin(Time.unscaledTime * 12f) > 0f);
            if (channel) fill = 1f - fill;

            windupLabel.text = r.Charging ? GameText.Format("hud.windup.charge", "{0}  {1:0}%", r.WindupName, fill * 100f)
                : r.Channeling ? GameText.Format("hud.windup.channel", "{0} (channel)  {1:0.00}s", r.WindupName, left)
                : GameText.Format("hud.windup.time", "{0}  {1:0.00}s", r.WindupName, left);
            windupBar.Fill(fill);

            string icon = r.WindupAttack == WindupKind.Ranged ? "ranged" : r.WindupAttack == WindupKind.Melee ? "melee" : null;
            if (icon != iconKind)
            {
                iconKind = icon;
                windupIcon.EnableInClassList("hidden", icon == null);
                if (icon != null) windupIcon.style.backgroundImage = new StyleBackground(icon == "ranged" ? HudIcons.Ranged : HudIcons.Melee);
            }
        }

        /// <summary>Important statuses (the status catalog's Important) as duration bars in their colour.</summary>
        private void ShowImportant(UnitHudModel.UnitReadout r, float clock)
        {
            int n = 0;
            if (!r.Dead)
                foreach (var id in r.Statuses)
                {
                    if (StatusDisplay.IsHidden(id)) continue;
                    var look = StatusDisplay.Get(id);
                    if (!look.Important) continue;
                    if (n == importantBars.Count)
                    {
                        var bar = new HudBar();
                        bar.AddToClassList("np__important-bar");
                        important.Add(bar);
                        importantBars.Add(bar);
                    }
                    var b = importantBars[n++];
                    b.RemoveFromClassList("hidden");
                    b.FillColor(look.Color);
                    b.Fill(ImportantFill(r, id, look, clock));
                }
            for (int i = n; i < importantBars.Count; i++) importantBars[i].AddToClassList("hidden");
        }

        /// <summary>How full an important status's bar is: its time left, the windup it lasts for, or full.</summary>
        private static float ImportantFill(UnitHudModel.UnitReadout r, string id, StatusDisplay.Look look, float clock)
        {
            StatusTimerInfo t;
            float left;
            if (r.Timers.TryGetValue(id, out t) && t.Duration > 0f) left = Mathf.Clamp01((t.ExpiresAt - clock) / t.Duration);
            else if (r.WindupName != null && !r.Charging && r.WindupFull > 0f) left = Mathf.Clamp01((r.WindupEnd - clock) / r.WindupFull);
            else left = 1f;
            return look.CountsUp ? 1f - left : left;
        }
    }
}
