using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Placeholder combat VFX and feedback, built entirely from code (pooled lines, two particle systems, IMGUI text)
    /// so it needs no art assets. Driven only by dispatched timeline events, so it stays in step with playback,
    /// slow motion, the order freeze and replays. Swap pieces for real effects as art arrives (see StyleFor).
    ///   Windups:   a charge ring at the feet, an aim line to the target, a ground telegraph for area attacks.
    ///   Resolves:  per-ability tracers, bolts, slashes, beams, shockwaves, chains, heals, buffs and lobbed traps.
    ///   Reactions: hit sparks + flash, damage numbers, miss/cover/dodge/block text, dodge afterimages, stun stars,
    ///              unravel and death bursts, interrupt shards, status pops and lasting status rings.
    /// Effects run on scaled time, so they freeze with the world while the player gives orders.
    /// </summary>
    public partial class CombatVfx : MonoBehaviour, IBattleBound   // accents (glow, flashes, dust, motes): CombatVfx.Glow.cs
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Director = s.Director;
            Camera = s.Camera;
            controller = s.Controller;
            maps = s.Maps;
        }

        private BattleController controller;
        private MapLoader maps;
        /// <summary>Solid cover the battle put down (a wall of nobody's: WallSystem.PlaceCover), by wall id.</summary>
        private readonly Dictionary<string, GameObject> placedCover = new Dictionary<string, GameObject>();

        public PlaybackDirector Director;
        public Camera Camera;
        [Range(0.5f, 2f)] public float TextScale = 1f;
        [Tooltip("Real seconds combat text (damage, STUNNED...) stays up.")]
        public float TextSeconds = 1.75f;
        [Tooltip("How much bigger a homing projectile (a barb that steers) is drawn than a straight one of the same size.")]
        [Range(1f, 4f)] public float HomingProjectileScale = 2f;

        public struct Style
        {
            public VfxKind Kind; public Color Color; public float Width; public bool Pierce;
            public Style(VfxKind kind, Color color, float width = 0.06f, bool pierce = false) { Kind = kind; Color = color; Width = width; Pierce = pierce; }
        }

        // Each ability's look is its ActionDefinition.Visuals; one left on Auto gets a style worked out from the ability (StyleFor).

        // Lasting statuses: ring colour at the feet and the word that pops when applied come from StatusDisplay.

        private static readonly Color TranscendColor = new Color(0.85f, 0.6f, 1f);

        private static readonly Color LightColor = new Color(0.55f, 0.9f, 1f);
        private static readonly Color HeavyColor = new Color(1f, 0.55f, 0.15f);

        // Range, Radius: the ability's as its user had them when it started (ActionStartedInfo): what the sim will use.
        // Locked: a hitscan shot stopped tracking (AimLocked): its aim line stays on LockedAt.
        private class Windup { public bool MadeHeavy; public bool Heavy { get { return MadeHeavy || Def.ShowsHeavyWindup; } } public ActionDefinition Def; public string ActorId, TargetId; public Vector3 TargetPos; public float Start, Duration, Range, Radius; public bool Locked; public Vector3 LockedAt; }
        /// <summary>Per actor: the range and radius of the ability it started last, for its resolve (an instant one has no windup entry).</summary>
        private readonly Dictionary<string, Vector2> lastReach = new Dictionary<string, Vector2>();

        /// <summary>A windup in progress, as the battle timeline shows it.</summary>
        public struct WindupView { public string ActorId, TargetId; public ActionDefinition Def; public float Start, ResolveAt; public Vector3 TargetPos; }

        public IEnumerable<WindupView> Windups
        {
            get { foreach (var w in windups) yield return new WindupView { ActorId = w.ActorId, TargetId = w.TargetId, Def = w.Def, Start = w.Start, ResolveAt = w.Start + w.Duration, TargetPos = w.TargetPos }; }
        }

        /// <summary>Treat this unit as hovered (target line, ring and label) even when the mouse isn't over it: the timeline.</summary>
        [System.NonSerialized] public string HoverOverride;
        private class LineFx
        {
            public Vector3[] Points; public Color Color; public float Width, EndWidth, Age, Life; public bool Sweep; public int Mode = -1;   // Mode: a VfxKit.Mode stroke (-1: the plain line)
            // A trail (a dash's streaks): its far end rides on Follow (plus FollowOffset) until the clock reaches FollowUntil,
            // then settles at FollowEnd and the line starts fading; it doesn't age while it grows.
            public Transform Follow; public Vector3 FollowOffset, FollowEnd; public float FollowUntil;
        }
        private class RingFx { public Vector3 Center; public float From, To, Width, Age, Life; public Color Color; public int Segments = 40; }
        private class TextFx { public Vector3 Pos; public string Text; public Color Color; public float Size, Age, Life, Weight = 1f; }   // Weight: outline thickness scale (a critical's number is heavier)
        private static readonly Color CritColor = Palette.Accent;

        private readonly Dictionary<string, ActionDefinition> defs = new Dictionary<string, ActionDefinition>();
        private readonly Dictionary<string, float> heights = new Dictionary<string, float>();
        private readonly List<Windup> windups = new List<Windup>();
        private readonly Dictionary<string, Vector3> lastAim = new Dictionary<string, Vector3>();   // per actor: where its latest action was aimed
        private readonly Dictionary<string, Windup> charges = new Dictionary<string, Windup>();   // charging units (Duration = time to full)
        private class DomeFx { public string ActorId, ActionId; public float Radius, Height, Start, EndsAt; public bool SlowsTime; public bool Anchored; public Vector3 Center; }   // SlowsTime: its statuses slow actions (a clock hand sweeps it); Anchored: a zone left at Center
        private class BlastFx
        {
            public string ActorId; public Vector3 Center; public float Radius, Start, At; public Color Color;
            public Vector3 From, To; public float MovedAt = -1f;   // one that follows a unit (Seek): on its way from From to To since MovedAt

            /// <summary>Put it where it is at 'now'.</summary>
            public void Move(float now)
            {
                if (MovedAt >= 0f) Center = Vector3.Lerp(From, To, (now - MovedAt) / (BattleSimulation.BlastMoveTicks * BattleSimulation.TickLength));
            }
        }
        private readonly Dictionary<string, BlastFx> blasts = new Dictionary<string, BlastFx>();   // delayed explosions waiting to go off
        private readonly Dictionary<string, WallInfo> walls = new Dictionary<string, WallInfo>();   // Obstruction's walls standing now
        private readonly Dictionary<string, Unit> summoned = new Dictionary<string, Unit>();       // units that joined mid-battle, as they arrived
        private readonly Dictionary<string, KeyValuePair<string, string>> beams = new Dictionary<string, KeyValuePair<string, string>>();   // channeling unit -> (the unit its channel links to, its ability)
        private readonly Dictionary<string, DomeFx> domes = new Dictionary<string, DomeFx>();   // aura id -> its dome (Sanctity, Chronosphere)
        private readonly Dictionary<string, KeyValuePair<string, QueuedActionInfo>> orders = new Dictionary<string, KeyValuePair<string, QueuedActionInfo>>();   // unit -> (target, order)
        private readonly List<LineFx> lines = new List<LineFx>();
        private readonly List<RingFx> rings = new List<RingFx>();
        private readonly List<TextFx> texts = new List<TextFx>();
        private readonly Dictionary<string, HashSet<string>> statuses = new Dictionary<string, HashSet<string>>();
        // Stunned units (stars over the head): from the Stun event until the unit is free again (UnitReady, a new action,
        // death). A stun's own duration isn't enough: a lift, a grab or a slam holds the unit stunned longer without a new event.
        private readonly HashSet<string> stunned = new HashSet<string>();

        /// <summary>The unit under the mouse (or the one the timeline points at), or null: the HUD shows its details panel.</summary>
        public string HoveredUnitId { get; private set; }

        /// <summary>An attack being wound up on the hovered unit: whose, what, and the seconds until it lands.</summary>
        public struct Threat { public string Attacker, Ability; public float Left; }

        /// <summary>What is being wound up on the hovered unit (for the details panel).</summary>
        public readonly List<Threat> HoverThreats = new List<Threat>();
        private readonly Dictionary<UnitView, float> flashes = new Dictionary<UnitView, float>();
        private readonly Dictionary<UnitView, Renderer[]> renderers = new Dictionary<UnitView, Renderer[]>();
        private readonly HashSet<UnitView> tinted = new HashSet<UnitView>();

        private WorldMarkers markers;
        private ParticleSystem sparks, puffs;
        private MaterialPropertyBlock block;
        private GUIStyle textStyle;

        private Camera Cam { get { return Camera != null ? Camera : Camera.main; } }
        private float Clock { get { return Director != null ? Director.PlaybackClock : 0f; } }

        // ------------------------------------------------------------------ setup

        private void Awake()
        {
            markers = new WorldMarkers(transform);
            block = new MaterialPropertyBlock();
            var mat = MakeParticleMaterial();
            sparks = MakeSystem("Sparks", mat, 1.2f, true);
            puffs = MakeSystem("Puffs", mat, -0.15f, false);
            SetUpAccents(mat);
            SetUpInk();
            // The tactical view (TacticalView: Alt), the storms units carry (MnemonicStormView) and BROKEN ASCENSION's look
            // (AscensionLook) are their own components on the battle root (BattleScene binds them).
        }

        private void OnEnable()
        {
            if (Director == null) return;
            Director.OnPlaybackReset += ResetAll;
            Director.OnEventDispatched += OnEvent;
            Director.OnCaughtUp += ClearMomentary;
        }

        private void OnDestroy() { DestroyRushes(); DestroyGuards(); }

        private void OnDisable()
        {
            if (Director == null) return;
            Director.OnPlaybackReset -= ResetAll;
            Director.OnEventDispatched -= OnEvent;
            Director.OnCaughtUp -= ClearMomentary;
        }

        /// <summary>A windup marker whose end moved (action speed changed mid-windup): as far along as it was at 'now', ending at 'end'.</summary>
        private static void Retime(Windup w, float now, float end)
        {
            float done = Mathf.Clamp01((now - w.Start) / Mathf.Max(0.01f, w.Duration));
            if (done >= 1f - 1e-3f) return;
            w.Duration = Mathf.Max(0.01f, (end - now) / (1f - done));
            w.Start = end - w.Duration;
        }

        /// <summary>
        /// After a rebuild from the start (PlaybackDirector.OnCaughtUp): every effect that only lasts a moment, set off by events
        /// long past (lines, rings, words over heads, flashes, slash streaks, sparks and smoke, glow, ink splats, point lights),
        /// is cleared. What still stands at this moment (windups, charges, domes, walls, blasts to come, beams, statuses,
        /// corpses, projectiles in flight) stays.
        /// </summary>
        private void ClearMomentary()
        {
            lines.Clear(); rings.Clear(); texts.Clear(); flashes.Clear(); slashRun.Clear(); slashAt.Clear();
            if (sparks != null) sparks.Clear();
            if (puffs != null) puffs.Clear();
            if (glow != null) glow.Clear();
            foreach (var f in flashPool) { f.Light.enabled = false; f.Age = f.Life = 0f; }
            corpses.RemoveAll(c => Clock >= c.At + UnitView.CrumbleSeconds);   // dust already: no more to throw up
            SettleEchoes();
            ResetInk();
        }

        private void ResetAll()
        {
            foreach (var v in meldHidden) if (v != null) foreach (var r in Renderers(v)) if (r != null) r.enabled = true;
            meldHidden.Clear();
            bullets.Clear(); chains.Clear(); splinters.Clear(); sparkClouds.Clear(); glimpses.Clear(); windups.Clear(); lines.Clear(); rings.Clear(); texts.Clear(); lastAim.Clear(); lastReach.Clear(); slashRun.Clear(); slashAt.Clear();
            statuses.Clear(); stunned.Clear(); flashes.Clear(); orders.Clear(); charges.Clear(); ClearRushes(); ClearGuards(); domes.Clear(); blasts.Clear(); links.Clear(); territories.Clear(); beams.Clear(); summoned.Clear(); walls.Clear(); teamNow.Clear();
            foreach (var c in placedCover.Values) if (c != null) Destroy(c);
            placedCover.Clear();
            sparks.Clear(); puffs.Clear();
            ResetAccents();
            ResetInk();
            defs.Clear(); heights.Clear();
            corpses.Clear();
            flying.Clear();
            if (Director == null || Director.Timeline == null || Director.Timeline.InitialState == null) return;
            foreach (var u in Director.Timeline.InitialState.Units)
            {
                heights[u.Id] = u.BodyHeight;
                foreach (var a in u.KnownActions()) AddDef(a);
            }
            foreach (var a in Director.Timeline.InitialState.ExtraActions) AddDef(a);   // BROKEN ASCENSION
        }

        private void AddDef(ActionDefinition a)
        {
            if (a == null || defs.ContainsKey(a.Id)) return;
            defs[a.Id] = a;
            AddDef(a.LinkedAction);
        }

        private static Material MakeParticleMaterial()
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var mat = new Material(shader);
            // Soft round dot, so particles read as sparks and puffs instead of squares.
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f)) / (size / 2f);
                    float a = Mathf.Clamp01(1f - d);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            tex.Apply();
            mat.mainTexture = tex;
            return mat;
        }

        private ParticleSystem MakeSystem(string name, Material mat, float gravity, bool stretch)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 3000;
            main.gravityModifier = gravity;
            main.startSpeed = 0f;
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = fade;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (stretch) { r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.05f; r.lengthScale = 1f; }
            ps.Play();
            return ps;
        }

        // ------------------------------------------------------------------ events

        private void OnEvent(TimelineEvent evt)
        {
            var actor = Director.FindView(evt.ActorId);
            var target = Director.FindView(evt.TargetId);
            Embellish(evt, actor, target);
            OnProjectileEvent(evt);

            switch (evt.Type)
            {
                case TacticsGame.Core.EventType.ActionStarted:
                {
                    var info = (ActionStartedInfo)evt.Payload;
                    if (!info.Free) { charges.Remove(evt.ActorId); stunned.Remove(evt.ActorId); }   // a released charge becomes an ordinary action; acting, it isn't stunned
                    if (info.Transcended && actor != null)
                    {
                        // Transcend: a violet flare, a closing ring and the word over the unit; inked, a sigil closing under it.
                        Burst(sparks, Chest(actor), 22, TranscendColor, 3.5f, 0.12f, 0.45f, Vector3.up * 1.5f);
                        if (Inked) { Sigil(actor.transform.position, 2f, 0.7f, 0.55f, TranscendColor, 200f); Rays(Chest(actor), TranscendColor, 2.2f, 0.35f); }
                        rings.Add(new RingFx { Center = actor.transform.position, From = 1.8f, To = 0.3f, Width = 0.1f, Life = 0.35f, Color = TranscendColor, Segments = 8 });
                        AddText(Head(actor) + Vector3.up * 0.9f, GameText.Get("float.transcend", "TRANSCEND"), TranscendColor, 20f);
                    }
                    lastAim[evt.ActorId] = info.TargetPos;   // an instant one (Lance of Destiny, released) has no windup entry to look at
                    lastReach[evt.ActorId] = new Vector2(info.Range, info.Radius);
                    ActionDefinition def;
                    if (actor == null || info.Windup <= 0f || !defs.TryGetValue(info.ActionId, out def)) break;
                    windups.Add(new Windup { MadeHeavy = info.Heavy, Def = def, ActorId = evt.ActorId, TargetId = evt.TargetId, TargetPos = info.TargetPos, Start = evt.SimTime, Duration = info.Windup, Range = info.Range, Radius = info.Radius });
                    break;
                }
                case TacticsGame.Core.EventType.ActionResolved:
                {
                    var id = ((ActionResolvedInfo)evt.Payload).ActionId;
                    var w = windups.Find(x => x.ActorId == evt.ActorId && x.Def.Id == id);
                    if (w != null) windups.Remove(w);
                    ActionDefinition def;
                    Vector3 aimed;
                    Vector2 reach;
                    if (w != null) reach = new Vector2(w.Range, w.Radius);
                    else if (!lastReach.TryGetValue(evt.ActorId ?? "", out reach)) reach = Vector2.zero;
                    if (actor != null && defs.TryGetValue(id, out def)) PlayResolve(def, actor, target, w != null ? w.TargetPos : def.Targeting == TargetType.Position && lastAim.TryGetValue(evt.ActorId, out aimed) ? aimed : actor.transform.position, CoverHit(evt), reach);
                    break;
                }
                case TacticsGame.Core.EventType.ActionInterrupted:
                {
                    windups.RemoveAll(x => x.ActorId == evt.ActorId);
                    charges.Remove(evt.ActorId);
                    if (actor == null) break;
                    var reason = ((InterruptInfo)evt.Payload).Reason ?? "";
                    if (reason == "execution") break;   // it only drops what it was doing, to take part
                    Burst(sparks, Chest(actor), 14, new Color(0.75f, 0.75f, 0.8f), 3f, 0.12f, 0.4f);
                    string word = reason == "charge broken" ? GameText.Get("float.charge_broken", "CHARGE BROKEN") : reason == "stutter" ? GameText.Get("float.stuttered", "STUTTERED") : reason == "mesmerize" ? GameText.Get("float.mesmerize", "MESMERIZE!") : reason == "condition lost" ? GameText.Get("float.cancelled", "CANCELLED") : reason.StartsWith("resume failed") ? GameText.Get("float.cant_follow_up", "CAN'T FOLLOW UP") : reason == "never came in range" ? GameText.Get("float.out_of_reach", "OUT OF REACH") : reason == "target lost" ? GameText.Get("float.target_lost", "TARGET LOST") : GameText.Get("float.interrupted", "INTERRUPTED");
                    AddText(Head(actor), word, new Color(0.8f, 0.8f, 0.85f), 15f);
                    break;
                }
                case TacticsGame.Core.EventType.Damage:
                {
                    if (target == null) break;
                    var d = (DamageInfo)evt.Payload;
                    bool heavy = d.Impact == ImpactType.Heavy;
                    Vector3 away = actor != null ? Flat(target.transform.position - actor.transform.position).normalized : Vector3.zero;
                    ActionDefinition hitBy = null;
                    bool execution = d.ActionId != null && defs.TryGetValue(d.ActionId, out hitBy) && ExecutionBehavior.Is(hitBy);   // its number shows however small
                    Color c = d.ActionId != null && defs.TryGetValue(d.ActionId, out hitBy) && hitBy.Visuals != null && hitBy.Visuals.IsSet ? Color.Lerp(hitBy.Visuals.Color, Color.white, 0.4f) : (heavy ? HeavyColor : LightColor);
                    Burst(sparks, Chest(target), Inked ? (heavy ? 14 : 6) : (heavy ? 28 : 12), c, heavy ? 7f : 4.5f, heavy ? 0.16f : 0.1f, 0.35f, away * 0.8f);
                    if (d.Amount >= 0.5f || execution) InkHit(Chest(target), away, HitColor(d.ActionId, heavy ? HeavyColor : InkEdge), heavy, d.Critical);   // ink edges in the ability's own colour
                    else if (d.BlockedAmount >= 0.5f || d.ShieldedAmount >= 0.5f) Rays(Chest(target) - away * 0.3f, new Color(0.6f, 0.85f, 1f), 1.2f, 0.2f);   // turned aside
                    if (d.ShieldedAmount > 0.5f && Inked) HaloFlash(Chest(target), 0.5f, 0.75f, 0.3f, new Color(0.7f, 0.9f, 1f));
                    if (heavy) rings.Add(new RingFx { Center = target.transform.position, From = 0.3f, To = 1.8f, Width = 0.1f, Life = 0.3f, Color = HeavyColor });
                    flashes[target] = 0.12f;
                    ActionDefinition hitDef;
                    if (d.Critical && (d.Amount >= 0.5f || d.BlockedAmount >= 0.5f))
                    {
                        // A critical strike: a bigger, heavier gold number, and CRITICAL over the target.
                        AddText(Head(target), d.Amount.ToString("0"), CritColor, heavy ? 34f : 28f, 2.4f);
                        AddText(Head(target) + Vector3.up * 0.6f, GameText.Get("float.critical", "CRITICAL"), CritColor, 18f, 1.8f);
                    }
                    else if (d.AsStrain >= 0.5f) AddText(Head(target), GameText.Format("float.strain_dealt", "+{0:0} STRAIN", d.AsStrain), new Color(0.75f, 0.55f, 1f), heavy ? 22f : 18f);   // Strange Axis: the damage came as strain
                    else if (d.Amount >= 0.5f || d.BlockedAmount >= 0.5f || execution) AddText(Head(target), d.Amount.ToString(execution && d.Amount < 1f ? "0.0" : "0"), heavy ? HeavyColor : Color.white, heavy ? 26f : 19f);
                    else if (defs.TryGetValue(d.ActionId ?? "", out hitDef) && hitDef.StrainOnTarget > 0.5f)
                        AddText(Head(target), GameText.Format("float.strain_dealt", "+{0:0} STRAIN", hitDef.StrainOnTarget), new Color(0.95f, 0.45f, 0.75f), 17f);   // a hit that only strains (Torrent of Strife)
                    if (d.ActionId == "fall")
                    {
                        // Hitting the ground: a dust ring where it landed.
                        Burst(puffs, target.transform.position + Vector3.up * 0.1f, 14, new Color(0.7f, 0.65f, 0.55f, 0.7f), 1.5f, 0.4f, 0.6f);
                        rings.Add(new RingFx { Center = target.transform.position, From = 0.3f, To = 1.4f, Width = 0.08f, Life = 0.35f, Color = new Color(1f, 0.6f, 0.3f) });
                    }
                    if (d.BlockedAmount > 0.01f) StrikeGuard(evt.TargetId, evt.SimTime);
                    if (d.BlockedAmount > 0.01f && Holds(evt.TargetId, StatusIds.Blocking))
                    {
                        // Its guard met it.
                        rings.Add(new RingFx { Center = target.transform.position, From = 1.2f, To = 0.4f, Width = 0.12f, Life = 0.3f, Color = new Color(0.55f, 0.85f, 1f), Segments = 6 });
                        AddText(Head(target) + Vector3.up * 0.7f, GameText.Get("float.guarded", "GUARDED!"), new Color(0.55f, 0.85f, 1f), 18f);
                    }
                    if (d.BlockedAmount > 0.5f)
                    {
                        Burst(sparks, Chest(target) - away * 0.3f, 8, new Color(0.5f, 0.7f, 1f), 3f, 0.08f, 0.25f, -away);
                        AddText(Head(target) + Vector3.up * 0.35f, GameText.Format("float.block", "BLOCK {0:0}", d.BlockedAmount), new Color(0.55f, 0.75f, 1f), 14f);
                    }
                    if (d.ShieldedAmount > 0.5f)
                        AddText(Head(target) + Vector3.up * (d.BlockedAmount > 0.5f ? 0.65f : 0.35f), GameText.Format("float.shield", "SHIELD {0:0}", d.ShieldedAmount), new Color(0.7f, 0.9f, 1f), 14f);
                    break;
                }
                case TacticsGame.Core.EventType.Miss:
                {
                    if (target == null) break;
                    var miss = (MissInfo)evt.Payload;
                    var reason = miss.Reason;
                    if (miss.HitCover)
                    {
                        // The shot slammed into the cover that saved the target: chips, sparks and dust off the cover.
                        Vector3 back = actor != null ? (Chest(actor) - miss.CoverPoint).normalized : Vector3.up;
                        Burst(sparks, miss.CoverPoint, 14, new Color(1f, 0.85f, 0.55f), 4f, 0.07f, 0.25f, back * 2f);
                        Burst(puffs, miss.CoverPoint, 12, new Color(0.62f, 0.57f, 0.5f, 0.8f), 1.1f, 0.3f, 0.8f, back * 0.8f + Vector3.up * 0.4f);
                        Burst(puffs, miss.CoverPoint, 6, new Color(0.35f, 0.32f, 0.28f, 0.9f), 2.5f, 0.09f, 0.5f, back * 1.5f);   // debris
                        rings.Add(new RingFx { Center = miss.CoverPoint, From = 0.05f, To = 0.5f, Width = 0.05f, Life = 0.25f, Color = new Color(1f, 0.85f, 0.55f), Segments = 16 });
                        AddText(miss.CoverPoint + Vector3.up * 0.6f, GameText.Get("float.cover", "COVER"), new Color(0.85f, 0.8f, 0.7f), 17f);
                        break;
                    }
                    string word = reason == "cover" ? GameText.Get("float.cover", "COVER") : reason == "out_of_range" ? GameText.Get("float.out_of_range", "OUT OF RANGE") : reason == "hidden" ? GameText.Get("float.hidden", "HIDDEN") : reason == "off_line" ? GameText.Get("float.missed", "MISSED") : GameText.Get("float.miss", "MISS");
                    Burst(puffs, target.transform.position + Vector3.up * 0.2f + Random.insideUnitSphere * 0.5f, 6, new Color(0.7f, 0.65f, 0.55f, 0.7f), 0.8f, 0.35f, 0.6f);
                    AddText(Head(target), word, new Color(0.75f, 0.75f, 0.75f), 17f);
                    break;
                }
                case TacticsGame.Core.EventType.Dodge:
                    if (target == null) break;
                    if (evt.TargetId == dodgeToldFor) dodgeToldFor = null;   // DodgeMoment tells it, once the camera is there
                    else AddText(Head(target), GameText.Get("float.dodge", "DODGE"), DodgeColor, 19f);
                    if (Inked)
                    {
                        // A sway out of the way: a short colour-split smear across the body.
                        Vector3 across = actor != null ? Vector3.Cross(Vector3.up, Flat(target.transform.position - actor.transform.position)).normalized : target.transform.right;
                        Smear(target.transform.position - across * 0.5f, target.transform.position + across * 0.5f, 0.3f, 0.16f);
                    }
                    break;
                case TacticsGame.Core.EventType.Dash:
                {
                    if (actor == null) break;
                    var dash = (DashInfo)evt.Payload;
                    if (!dash.Settle && !dash.Step) EndRush(evt.ActorId);   // knocked or taken out of a Transcended Move
                    if (dash.Settle || dash.Step) break;   // a small shuffle out of someone's body, or a step in behind a strike: no effect
                    if (dash.Teleport)
                    {
                        // Folded out of one place and into another: an imploding ring where it was, a bursting one where it is.
                        Color warp = new Color(0.75f, 0.45f, 1f);
                        rings.Add(new RingFx { Center = dash.From, From = 1.2f, To = 0.1f, Width = 0.08f, Life = 0.3f, Color = warp, Segments = 24 });
                        Burst(sparks, dash.From + Vector3.up * 1f, 16, warp, 2.5f, 0.08f, 0.3f);
                        rings.Add(new RingFx { Center = dash.To, From = 0.1f, To = 1.4f, Width = 0.1f, Life = 0.4f, Color = warp, Segments = 24 });
                        Burst(puffs, dash.To + Vector3.up * 0.8f, 14, WithAlpha(warp, 0.6f), 1.2f, 0.3f, 0.6f, Vector3.up);
                        if (Inked) { Rays(dash.To + Vector3.up * 1f, warp, 1.8f, 0.25f); VfxKit.Burst(splats, dash.From + Vector3.up * 1f, 1, warp, 0f, 1.1f, 0.3f); }
                        if (!dash.Blink) AddText(dash.To + Vector3.up * (HeightOf(actor) + 0.6f), GameText.Get("float.warped", "WARPED"), warp, 16f);   // sent, not its own blink
                        break;
                    }
                    if (dash.Fall) break;   // the Fall event and the landing's Damage show it
                    if (dash.Forced)
                    {
                        BeginTrail(actor, dash.To, dash.Duration);   // the streak grows behind it as it goes
                        AddLine(new[] { dash.From + Vector3.up * 0.8f, dash.To + Vector3.up * 0.8f }, new Color(1f, 0.6f, 0.3f), 0.18f, 0.4f);
                        Burst(puffs, dash.To + Vector3.up * 0.1f, 10, new Color(0.7f, 0.65f, 0.55f, 0.7f), 1.2f, 0.4f, 0.6f);
                        EndTrail();
                    }
                    else BeginEchoes(evt.ActorId, dash, evt.SimTime);   // silhouettes of itself, as on a Transcended Move
                    break;
                }
                case TacticsGame.Core.EventType.MoveStarted:
                    BeginRush(evt.ActorId, (MoveInfo)evt.Payload, evt.SimTime);
                    break;
                case TacticsGame.Core.EventType.TranscendedFlight:
                    BeginRush(evt.ActorId, (MoveInfo)evt.Payload, evt.SimTime);
                    if (actor != null) Burst(puffs, actor.transform.position + Vector3.up * 0.1f, 12, Palette.Dust, 1.5f, 0.4f, 0.5f);
                    break;
                case TacticsGame.Core.EventType.MoveEnded:
                    EndRush(evt.ActorId);
                    break;
                case TacticsGame.Core.EventType.Landed:
                    EndRush(evt.ActorId);
                    if (actor != null) Burst(puffs, actor.transform.position + Vector3.up * 0.1f, 10, Palette.Dust, 1.3f, 0.4f, 0.5f);
                    break;
                case TacticsGame.Core.EventType.GuardRaised:
                    RaiseShield(evt.ActorId, (GuardInfo)evt.Payload, evt.SimTime);
                    break;
                case TacticsGame.Core.EventType.GuardBroke:
                    BreakShield(evt.ActorId, evt.SimTime);
                    break;
                case TacticsGame.Core.EventType.Jump:
                    if (actor != null) Burst(puffs, ((JumpInfo)evt.Payload).From + Vector3.up * 0.1f, 6, new Color(0.7f, 0.65f, 0.55f, 0.6f), 0.8f, 0.3f, 0.45f);
                    break;
                case TacticsGame.Core.EventType.DropStarted:
                {
                    // Where it will land: a ring that closes in over the drop, and a warning above it.
                    var d = (DropInfo)evt.Payload;
                    Color warn = new Color(1f, 0.55f, 0.3f);
                    rings.Add(new RingFx { Center = d.To + Vector3.up * 0.05f, From = 2.2f, To = 0.5f, Width = 0.12f, Life = Mathf.Max(0.3f, d.Seconds), Color = warn, Segments = 32 });
                    AddText(d.To + Vector3.up * 2.4f, GameText.Get("float.incoming", "INCOMING"), warn, 17f);
                    break;
                }
                case TacticsGame.Core.EventType.Lift:
                {
                    if (target == null) break;
                    var l = (LiftInfo)evt.Payload;
                    Color pale = new Color(0.95f, 0.9f, 1f);
                    rings.Add(new RingFx { Center = l.From, From = 0.2f, To = 1.6f, Width = 0.1f, Life = 0.5f, Color = pale, Segments = 32 });
                    for (float h = 0.5f; h < l.To.y - l.From.y; h += 1f) Burst(puffs, l.From + Vector3.up * h, 2, WithAlpha(pale, 0.5f), 0.4f, 0.3f, 0.8f, Vector3.up * 2f);
                    AddText(l.To + Vector3.up * (HeightOf(target) + 0.5f), l.Hover ? GameText.Get("float.airborne", "AIRBORNE") : GameText.Get("float.suspended", "SUSPENDED"), pale, 17f);   // its own leap, or lifted
                    break;
                }
                case TacticsGame.Core.EventType.Carry:
                {
                    if (target == null || !((CarryInfo)evt.Payload).Carrying) break;
                    Color grip = new Color(0.85f, 0.6f, 0.35f);
                    rings.Add(new RingFx { Center = target.transform.position, From = 1.2f, To = 0.3f, Width = 0.1f, Life = 0.3f, Color = grip, Segments = 8 });
                    AddText(Head(target) + Vector3.up * 0.6f, GameText.Get("float.grabbed", "GRABBED!"), grip, 19f);
                    break;
                }
                case TacticsGame.Core.EventType.Fall:
                {
                    if (target == null) break;
                    var fall = (FallInfo)evt.Payload;
                    AddText(Head(target) + Vector3.up * 0.6f, fall.FromJump ? GameText.Get("float.knocked_out_of_the_air", "KNOCKED OUT OF THE AIR!") : GameText.Get("float.knocked_down", "KNOCKED DOWN"), new Color(1f, 0.6f, 0.3f), 18f);
                    break;
                }
                case TacticsGame.Core.EventType.Stun:
                {
                    if (target == null) break;
                    stunned.Add(evt.TargetId);
                    AddText(Head(target) + Vector3.up * 0.3f, GameText.Get("float.stunned", "STUNNED"), new Color(1f, 0.9f, 0.3f), 15f);
                    break;
                }
                case TacticsGame.Core.EventType.AuraStarted:
                {
                    var a = (AuraInfo)evt.Payload;
                    ActionDefinition auraDef;
                    bool slows = defs.TryGetValue(a.ActionId ?? "", out auraDef) && auraDef.AuraStatuses != null && auraDef.AuraStatuses.Exists(s => s != null && s.Total(StatId.ActionSpeed, true) < 1f);
                    domes[a.Id] = new DomeFx { ActorId = evt.ActorId, ActionId = a.ActionId, Radius = a.Radius, Height = a.Height, Start = evt.SimTime, EndsAt = a.EndsAt, SlowsTime = slows, Anchored = a.Anchored, Center = a.Center };
                    if (a.Anchored) rings.Add(new RingFx { Center = a.Center, From = 0.3f, To = a.Radius, Width = 0.12f, Life = 0.3f, Color = DomeColor(a.ActionId), Segments = 48 });
                    else if (actor != null) rings.Add(new RingFx { Center = actor.transform.position, From = 0.3f, To = a.Radius, Width = 0.12f, Life = 0.3f, Color = DomeColor(a.ActionId), Segments = 48 });
                    break;
                }
                case TacticsGame.Core.EventType.UnitSpawned:
                {
                    // A summon arrives (its view was just made: SummonViews): learn its abilities, and a dark burst where it stands.
                    var s = (SpawnInfo)evt.Payload;
                    if (s.Unit != null) { heights[s.Unit.Id] = s.Unit.BodyHeight; summoned[s.Unit.Id] = s.Unit; foreach (var a in s.Unit.KnownActions()) AddDef(a); }
                    var at = s.Unit != null ? s.Unit.Position : Vector3.zero;
                    Burst(puffs, at + Vector3.up * 0.4f, 18, new Color(0.25f, 0.15f, 0.35f, 0.8f), 1.4f, 0.45f, 0.8f, Vector3.up);
                    rings.Add(new RingFx { Center = at, From = 1.2f, To = 0.2f, Width = 0.08f, Life = 0.4f, Color = new Color(0.55f, 0.45f, 0.85f), Segments = 24 });
                    break;
                }
                case TacticsGame.Core.EventType.TeamChanged:
                    if (evt.Payload is Team) teamNow[evt.ActorId] = (Team)evt.Payload;
                    break;
                case TacticsGame.Core.EventType.FormChanged:
                {
                    // The Forsaken changes: Diverged, its monstrous form explodes outward from a burst of jagged darkness;
                    // Composed, the beast bursts into jagged shapes and it is left kneeling.
                    if (actor == null) break;
                    bool diverged = evt.Payload is bool && (bool)evt.Payload;
                    MakinaLooks.SetForsakenForm(actor, diverged);
                    Vector3 at = Chest(actor);
                    var dark = new Color(0.12f, 0.05f, 0.16f, 0.9f);
                    if (Inked) VfxKit.Burst(shards, at, diverged ? 36 : 24, diverged ? InkEdge : new Color(0.75f, 0.75f, 0.85f), diverged ? 10f : 7f, 0.3f, 0.7f, Vector3.up * 2f);
                    Burst(puffs, at, diverged ? 30 : 18, dark, diverged ? 4f : 2.5f, 0.9f, 0.9f, Vector3.up);
                    rings.Add(new RingFx { Center = actor.transform.position, From = 0.4f, To = diverged ? 5f : 3f, Width = 0.18f, Life = 0.45f, Color = new Color(0.5f, 0.2f, 0.6f), Segments = 7 });
                    AddText(Head(actor) + Vector3.up * 0.5f, diverged ? GameText.Get("float.diverged", "DIVERGED") : GameText.Get("float.composed", "COMPOSED"), new Color(0.8f, 0.6f, 1f), 24f, 1.6f);
                    break;
                }
                case TacticsGame.Core.EventType.WallRaised:
                {
                    var w = (WallInfo)evt.Payload;
                    if (w.ActionId == null && maps != null)
                    {
                        // Cover put down from outside the battle (the tutorial's): a solid block, not Obstruction's smoke.
                        GameObject old;
                        if (placedCover.TryGetValue(w.Id, out old) && old != null) Destroy(old);
                        placedCover[w.Id] = maps.CreatePlacedCover(w.From, w.To, w.Height, w.Thickness);
                        for (int i = 0; i <= 6; i++) Burst(puffs, Vector3.Lerp(w.From, w.To, i / 6f) + Vector3.up * 0.2f, 2, WallSmoke, 1f, 0.6f, 0.6f, Vector3.up);
                        break;
                    }
                    walls[w.Id] = w;
                    // Smoke rolling up along its length as it rises.
                    for (int i = 0; i <= 8; i++) Burst(puffs, Vector3.Lerp(w.From, w.To, i / 8f) + Vector3.up * 0.3f, 3, WallSmoke, 1.2f, 0.9f, 0.8f, Vector3.up * 1.5f);
                    break;
                }
                case TacticsGame.Core.EventType.WallEnded:
                {
                    WallInfo w;
                    GameObject cover;
                    if (placedCover.TryGetValue(((WallInfo)evt.Payload).Id ?? "", out cover)) { if (cover != null) Destroy(cover); placedCover.Remove(((WallInfo)evt.Payload).Id); break; }
                    if (!walls.TryGetValue(((WallInfo)evt.Payload).Id ?? "", out w)) break;
                    walls.Remove(w.Id);
                    for (int i = 0; i <= 8; i++) Burst(puffs, Vector3.Lerp(w.From, w.To, i / 8f) + Vector3.up * 1.5f, 3, WithAlpha(WallSmoke, 0.35f), 1.6f, 1f, 0.7f, Vector3.up);
                    break;
                }
                case TacticsGame.Core.EventType.AimLocked:
                {
                    var w = windups.Find(x => x.ActorId == evt.ActorId);
                    if (w != null) { w.Locked = true; w.LockedAt = (Vector3)evt.Payload; }
                    break;
                }
                case TacticsGame.Core.EventType.BlastPending:
                {
                    var b = (BlastInfo)evt.Payload;
                    blasts[b.Id] = new BlastFx { ActorId = evt.ActorId, Center = b.Center, Radius = b.Radius, Start = evt.SimTime, At = b.At, Color = DomeColor(b.ActionId) };
                    break;
                }
                case TacticsGame.Core.EventType.BlastMoved:
                {
                    var b = (BlastInfo)evt.Payload;
                    BlastFx fx;
                    if (blasts.TryGetValue(b.Id, out fx)) { fx.From = fx.Center; fx.To = b.Center; fx.MovedAt = evt.SimTime; }
                    break;
                }
                case TacticsGame.Core.EventType.BlastCancelled:
                    blasts.Remove(((BlastInfo)evt.Payload).Id);
                    break;
                case TacticsGame.Core.EventType.TerritoryChanged:
                {
                    var t = (TerritoryInfo)evt.Payload;
                    if (t.Active) territories[evt.ActorId] = new TerritoryFx { CentreId = evt.TargetId, Info = t }; else territories.Remove(evt.ActorId);
                    break;
                }
                case TacticsGame.Core.EventType.BlastDetonated:
                {
                    var b = (BlastInfo)evt.Payload;
                    blasts.Remove(b.Id);
                    Color c = DomeColor(b.ActionId);
                    rings.Add(new RingFx { Center = b.Center, From = 0.3f, To = b.Radius * 1.3f, Width = 0.16f, Life = 0.35f, Color = c, Segments = 40 });
                    rings.Add(new RingFx { Center = b.Center, From = b.Radius, To = b.Radius * 0.2f, Width = 0.08f, Life = 0.3f, Color = Color.white, Segments = 40 });
                    Burst(sparks, b.Center + Vector3.up * 0.4f, 26, Color.Lerp(c, Color.white, 0.3f), 6f, 0.15f, 0.45f, Vector3.up * 0.8f);
                    Burst(puffs, b.Center + Vector3.up * 0.2f, 12, WithAlpha(c, 0.6f), 1.6f, 0.5f, 0.6f, Vector3.up);
                    break;
                }
                case TacticsGame.Core.EventType.ExecutionStarted:
                case TacticsGame.Core.EventType.ExecutionHold:
                case TacticsGame.Core.EventType.ExecutionStrike:
                    OnExecutionEvent(evt, actor, target);   // CombatVfx.Executions.cs
                    break;
                case TacticsGame.Core.EventType.AbilityFx:
                {
                    var f = (FxInfo)evt.Payload;
                    if (f.Kind == "howl") PlayHowl(f);
                    else if (f.Kind == "glimpse" && evt.ActorId != null) glimpses[evt.ActorId] = f;   // DrawGlimpses, until its channel ends
                    else if (PlayExecutionFx(f)) { }
                    else if (PlayDirectiveFx(f, actor, target)) { }   // the fate kit and the directives: CombatVfx.Directives.cs
                    else if (f.Kind == "purge_minds")
                    {
                        // PURGE MINDS: a white-violet shock rolling out over the map, and a flash at the Obliterator.
                        var c = new Color(0.85f, 0.75f, 1f);
                        rings.Add(new RingFx { Center = f.Center, From = 0.5f, To = f.Radius * 1.5f, Width = 0.35f, Life = 0.6f, Color = c, Segments = 72 });
                        rings.Add(new RingFx { Center = f.Center, From = 0.3f, To = f.Radius * 0.5f, Width = 0.15f, Life = 0.4f, Color = Color.white, Segments = 48 });
                        Burst(sparks, f.Center + Vector3.up * 1f, 30, c, 6f, 0.12f, 0.5f, Vector3.up);
                    }
                    else if (f.Kind == PurposeBehavior.Id)
                    {
                        // PURPOSE: the Martyr comes apart: a black and violet blast rolling out to its edge.
                        var c = new Color(0.6f, 0.2f, 0.85f);
                        rings.Add(new RingFx { Center = f.Center, From = 0.5f, To = f.Radius, Width = 0.6f, Life = 0.45f, Color = c, Segments = 96 });
                        rings.Add(new RingFx { Center = f.Center, From = 0.3f, To = f.Radius * 0.6f, Width = 0.3f, Life = 0.3f, Color = Color.white, Segments = 64 });
                        Burst(sparks, f.Center + Vector3.up, 60, c, 14f, 0.2f, 0.7f, Vector3.up * 2f);
                        Burst(puffs, f.Center + Vector3.up, 60, new Color(0.05f, 0.02f, 0.08f, 0.9f), 11f, 1.6f, 1.2f, Vector3.up);
                    }
                    else if (f.Kind == "storm_rise")
                    {
                        // The Mnemonic Storm raises the fallen: grey smoke pulled up off the body.
                        rings.Add(new RingFx { Center = f.Center, From = 1.6f, To = 0.2f, Width = 0.1f, Life = 0.5f, Color = new Color(0.7f, 0.75f, 0.85f), Segments = 24 });
                        Burst(puffs, f.Center + Vector3.up * 0.3f, 16, new Color(0.55f, 0.6f, 0.7f, 0.7f), 1.4f, 0.5f, 0.8f, Vector3.up * 1.5f);
                    }
                    else if (f.Kind == "rift")
                    {
                        // Distortion's rift: rings collapsing inward where the caster stood, and a dark spray.
                        var c = new Color(0.65f, 0.25f, 0.75f);
                        rings.Add(new RingFx { Center = f.Center, From = f.Radius, To = 0.2f, Width = 0.14f, Life = 0.45f, Color = c, Segments = 40 });
                        rings.Add(new RingFx { Center = f.Center, From = f.Radius * 0.6f, To = 0.1f, Width = 0.08f, Life = 0.35f, Color = Color.white, Segments = 40 });
                        Burst(puffs, f.Center + Vector3.up * 0.5f, 20, new Color(0.3f, 0.1f, 0.35f, 0.85f), 2f, 0.5f, 0.7f);
                    }
                    else if (f.Kind == "parry")
                    {
                        // A parry turns the hit: white light bursting off the blade, a halo flash, the word.
                        Vector3 at = actor != null ? Chest(actor) : f.Center + Vector3.up;
                        Rays(at, Color.white, 2.4f, 0.3f);
                        if (Inked) HaloFlash(at, 0.35f, 0.9f, 0.3f, new Color(0.9f, 0.95f, 1f));
                        Burst(sparks, at, 16, new Color(0.9f, 0.95f, 1f), 5f, 0.1f, 0.3f);
                        if (actor != null) AddText(Head(actor) + Vector3.up * 0.6f, GameText.Get("float.parry", "PARRY"), new Color(0.9f, 0.95f, 1f), 20f, 1.6f);
                    }
                    else if (f.Kind == "feint")
                    {
                        // Feint: a quick pale cut that stops short, and the word; a feint it couldn't Block flashes pink (strain).
                        bool blocked = f.Radius > 0.5f;
                        var c = blocked ? new Color(0.85f, 0.9f, 1f) : new Color(0.95f, 0.45f, 0.75f);
                        AddLine(new[] { f.From + Vector3.up * 1.1f, Vector3.Lerp(f.From, f.Center, 0.7f) + Vector3.up * 1.1f }, c, 0.06f, 0.2f, 0.01f);
                        if (target != null) AddText(Head(target) + Vector3.up * 0.3f, blocked ? GameText.Get("float.feint", "FEINT") : GameText.Get("float.strain_added", "+STRAIN"), c, 17f);
                    }
                    else if (f.Kind == "contempt")
                    {
                        // Contempt: violet rings closing on the target as the Duelist arrives.
                        var c = new Color(0.7f, 0.5f, 1f);
                        rings.Add(new RingFx { Center = f.Center, From = 1.6f, To = 0.4f, Width = 0.1f, Life = 0.35f, Color = c, Segments = 6 });
                        Burst(sparks, f.Center + Vector3.up * 0.5f, 14, c, 3f, 0.12f, 0.35f);
                    }
                    else if (f.Kind == "countersign")
                    {
                        // Countersign: a gold line to the marked enemy, a sigil ring on it, the word.
                        var c = new Color(1f, 0.85f, 0.4f);
                        AddLine(new[] { f.From + Vector3.up, f.Center + Vector3.up }, c, 0.04f, 0.3f, 0.01f);
                        rings.Add(new RingFx { Center = f.Center, From = 0.4f, To = 1.3f, Width = 0.07f, Life = 0.45f, Color = c, Segments = 4 });
                        if (target != null) AddText(Head(target) + Vector3.up * 0.3f, GameText.Get("float.countersign", "COUNTERSIGN"), c, 16f);
                    }
                    else if (f.Kind == "countersign_blink")
                    {
                        // The Duelist steps in front of its ally: a gold streak from where it stood, a ring where it lands.
                        var c = new Color(1f, 0.85f, 0.4f);
                        AddLine(new[] { f.From + Vector3.up, f.Center + Vector3.up }, c, 0.12f, 0.3f, 0.03f);
                        rings.Add(new RingFx { Center = f.Center, From = 1.3f, To = 0.3f, Width = 0.09f, Life = 0.3f, Color = c, Segments = 4 });
                        if (actor != null) AddText(Head(actor) + Vector3.up * 0.3f, GameText.Get("float.intercept", "INTERCEPT"), c, 18f);
                    }
                    else if (f.Kind == "wrathful_reflection")
                    {
                        // Wrathful Reflection: an ember-red halo around the shielded ally.
                        var c = new Color(1f, 0.45f, 0.3f);
                        rings.Add(new RingFx { Center = f.Center, From = 0.3f, To = 1.4f, Width = 0.1f, Life = 0.4f, Color = c, Segments = 32 });
                        Burst(sparks, f.Center + Vector3.up, 12, c, 2.5f, 0.1f, 0.4f, Vector3.up);
                    }
                    else if (f.Kind == "reflect")
                    {
                        // A reflected share flying back at the attacker.
                        var c = new Color(1f, 0.45f, 0.3f);
                        AddLine(new[] { f.From + Vector3.up, f.Center + Vector3.up }, c, 0.1f, 0.25f, 0.02f);
                        AddLine(new[] { f.From + Vector3.up, f.Center + Vector3.up }, Color.white, 0.03f, 0.2f);
                    }
                    else if (f.Kind == "vindication")
                    {
                        // Vindication's blink past its NEMESIS: a red streak from where the Duelist stood, rings at both ends.
                        var c = new Color(0.95f, 0.25f, 0.2f);
                        AddLine(new[] { f.From + Vector3.up, f.Center + Vector3.up }, c, 0.12f, 0.35f, 0.03f);
                        AddLine(new[] { f.From + Vector3.up, f.Center + Vector3.up }, Color.white, 0.03f, 0.25f);
                        rings.Add(new RingFx { Center = f.From, From = 0.3f, To = 1.2f, Width = 0.08f, Life = 0.35f, Color = c, Segments = 3 });
                        rings.Add(new RingFx { Center = f.Center, From = 1.2f, To = 0.3f, Width = 0.08f, Life = 0.35f, Color = c, Segments = 3 });
                    }
                    else if (f.Kind == "quell")
                    {
                        // Quell The Uproar: a heavy wave rolling out to its radius, and a second one behind it.
                        var c = new Color(0.45f, 0.55f, 0.9f);
                        rings.Add(new RingFx { Center = f.Center, From = 0.5f, To = f.Radius, Width = 0.2f, Life = 0.4f, Color = c, Segments = 48 });
                        rings.Add(new RingFx { Center = f.Center, From = 0.2f, To = f.Radius * 0.7f, Width = 0.08f, Life = 0.5f, Color = Color.white, Segments = 48 });
                        Burst(puffs, f.Center + Vector3.up * 0.3f, 16, new Color(0.35f, 0.4f, 0.6f, 0.6f), 3f, 0.4f, 0.5f);
                    }
                    else if (f.Kind == "mindmeld")
                    {
                        // Mindmeld: a calm thread to the ally, its debuffs lifting off in a ring.
                        var c = new Color(0.6f, 1f, 0.85f);
                        if (actor != null && target != null) AddLine(new[] { Chest(actor), Chest(target) }, c, 0.06f, 0.4f, 0.02f);
                        rings.Add(new RingFx { Center = f.Center, From = 0.4f, To = 1.3f, Width = 0.06f, Life = 0.5f, Color = c, Segments = 36 });
                    }
                    else if (f.Kind == "displacement")
                    {
                        // Theory Of Displacement: a line between the two units, with rings pulling in (or, Transcended, pushing out).
                        var c = new Color(0.75f, 0.6f, 1f);
                        bool apart = f.Radius > 0.5f;
                        AddLine(new[] { f.From + Vector3.up, f.Center + Vector3.up }, c, 0.05f, 0.35f, 0.02f);
                        foreach (var p in new[] { f.From, f.Center })
                            rings.Add(new RingFx { Center = p, From = apart ? 0.3f : 1.4f, To = apart ? 1.4f : 0.3f, Width = 0.07f, Life = 0.35f, Color = c, Segments = 24 });
                    }
                    else if (f.Kind == "imprint")
                    {
                        // Imprint Upon Itself: a thread from the squad unit to the part, and a ring closing on the part.
                        Vector3 from = target != null ? Chest(target) : f.From + Vector3.up;
                        Vector3 to = actor != null ? Chest(actor) : f.Center + Vector3.up;
                        AddLine(new[] { from, to }, PerplexityA, 0.1f, 0.45f, 0.03f);
                        AddLine(new[] { from, to }, Color.white, 0.03f, 0.3f);
                        rings.Add(new RingFx { Center = f.Center, From = 1.6f, To = 0.2f, Width = 0.08f, Life = 0.4f, Color = PerplexityB, Segments = 6 });
                    }
                    else if (f.Kind == "fissure")
                    {
                        // Fissure: the stretch of crack its front just ran along, splitting the ground, with dust thrown up.
                        var c = new Color(0.55f, 0.38f, 0.22f);
                        Vector3 a = f.From + Vector3.up * 0.04f, b = f.Center + Vector3.up * 0.04f;
                        Vector3 side = Vector3.Cross(Vector3.up, Flat(b - a).normalized) * 0.12f;
                        AddLine(new[] { a, (a + b) / 2f + side, b }, new Color(0.08f, 0.05f, 0.03f), 0.22f, 2.2f);
                        AddLine(new[] { a, (a + b) / 2f + side, b }, c, 0.08f, 1.4f);
                        Burst(puffs, b + Vector3.up * 0.2f, 8, new Color(0.6f, 0.48f, 0.34f, 0.75f), 1.6f, 0.45f, 0.6f, Vector3.up * 1.5f);
                    }
                    else if (f.Kind == "stomp")
                    {
                        var c = new Color(0.7f, 0.55f, 0.35f);
                        rings.Add(new RingFx { Center = f.Center, From = 0.3f, To = f.Radius, Width = 0.15f, Life = 0.35f, Color = c, Segments = 40 });
                        Burst(puffs, f.Center + Vector3.up * 0.2f, 14, new Color(0.6f, 0.48f, 0.34f, 0.7f), 2.5f, 0.5f, 0.5f, Vector3.up * 0.6f);
                    }
                    else if (f.Kind == "equipose")
                    {
                        // EQUIPOSE: the wave of strife rolling out to its edge.
                        var c = new Color(0.55f, 1f, 0.45f);
                        rings.Add(new RingFx { Center = f.Center, From = 0.5f, To = f.Radius, Width = 0.4f, Life = 0.7f, Color = c, Segments = 72 });
                        rings.Add(new RingFx { Center = f.Center, From = 0.3f, To = f.Radius * 0.8f, Width = 0.15f, Life = 0.6f, Color = Color.white, Segments = 72 });
                        Burst(puffs, f.Center + Vector3.up * 0.4f, 30, WithAlpha(c, 0.6f), 5f, 0.5f, 0.7f, Vector3.up * 0.5f);
                    }
                    else if (f.Kind == "split")
                    {
                        // Split The Minds: the one becomes four, and the pulse rolls out over the whole field.
                        rings.Add(new RingFx { Center = f.Center, From = 0.5f, To = f.Radius, Width = 0.35f, Life = 1.2f, Color = PerplexityA, Segments = 72 });
                        rings.Add(new RingFx { Center = f.Center, From = 0.3f, To = f.Radius * 0.7f, Width = 0.2f, Life = 1f, Color = PerplexityB, Segments = 72 });
                        rings.Add(new RingFx { Center = f.Center, From = 4f, To = 0.2f, Width = 0.2f, Life = 0.6f, Color = Color.white, Segments = 40 });
                        Burst(sparks, f.Center + Vector3.up * 1f, 60, PerplexityA, 9f, 0.15f, 0.8f, Vector3.up * 2f);
                        Burst(puffs, f.Center + Vector3.up * 0.5f, 30, WithAlpha(PerplexityB, 0.7f), 3f, 0.6f, 1f, Vector3.up);
                    }
                    else if (f.Kind == "freedoms_embrace")
                    {
                        // Freedom's Embrace: time snaps back with a ring that sweeps the field from the one who took it.
                        rings.Add(new RingFx { Center = f.Center, From = 0.5f, To = f.Radius, Width = 0.3f, Life = 0.9f, Color = new Color(0.65f, 0.35f, 1f), Segments = 72 });
                        rings.Add(new RingFx { Center = f.Center, From = 0.3f, To = f.Radius * 0.5f, Width = 0.15f, Life = 0.7f, Color = Color.white, Segments = 72 });
                        Burst(sparks, f.Center + Vector3.up * 1f, 40, new Color(0.75f, 0.5f, 1f), 7f, 0.12f, 0.6f, Vector3.up * 1.5f);
                    }
                    else if (f.Kind == "close_the_loop" || f.Kind == "meld" || f.Kind == "unmeld")
                    {
                        // The loop closing on its target, or Stitch going into / coming out of one: a collapsing ring and a puff.
                        var c = f.Kind == "close_the_loop" ? new Color(1f, 0.85f, 0.4f) : PerplexityB;
                        rings.Add(new RingFx { Center = f.Center, From = 2f, To = 0.2f, Width = 0.1f, Life = 0.35f, Color = c, Segments = 36 });
                        Burst(puffs, f.Center + Vector3.up * 0.8f, 14, WithAlpha(c, 0.7f), 1.6f, 0.4f, 0.5f, Vector3.up);
                    }
                    else if (f.Kind == "chain_on")
                    {
                        if (evt.ActorId != null && evt.TargetId != null) chains[evt.TargetId] = new ChainFx { AnchorId = evt.ActorId, Length = f.Radius, Color = DomeColor(f.ActionId) };
                    }
                    else if (f.Kind == "chain_off")
                    {
                        if (evt.TargetId != null) chains.Remove(evt.TargetId);
                    }
                    else if (f.Kind == SoulLinkHealBehavior.LinkOn)
                    {
                        if (evt.ActorId != null && evt.TargetId != null) links.Add(new LinkFx { FromId = evt.ActorId, ToId = evt.TargetId, Color = DomeColor(f.ActionId) });
                    }
                    else if (f.Kind == SoulLinkHealBehavior.LinkOff) links.RemoveAll(l => l.StatusId == null && l.FromId == evt.ActorId && l.ToId == evt.TargetId);
                    else if (f.Kind == "chain_snap")
                    {
                        // The chain snapping taut: a bright flash along it and sparks on the yanked unit.
                        var c = new Color(0.9f, 0.92f, 1f);
                        Vector3 from = actor != null ? Chest(actor) : f.From + Vector3.up * 1f;
                        Vector3 to = target != null ? Chest(target) : f.Center + Vector3.up * 1f;
                        AddLine(new[] { from, to }, c, 0.14f, 0.3f, 0.05f);
                        Burst(sparks, to, 16, c, 4f, 0.1f, 0.35f);
                    }
                    else if (f.Kind == "redirect")
                    {
                        if (evt.ActorId != null && evt.TargetId != null) bullets[evt.ActorId] = evt.TargetId;   // the bullet moved on
                        KeyValuePair<string, string> link;
                        if (evt.ActorId != null && evt.TargetId != null && beams.TryGetValue(evt.ActorId, out link)) beams[evt.ActorId] = new KeyValuePair<string, string>(evt.TargetId, link.Value);
                        // Soulseeker's bullet sent on: a bright tracer from where it was to its new target.
                        var c = new Color(0.55f, 0.95f, 1f);
                        Vector3 to = target != null ? Chest(target) : f.Center + Vector3.up * 1f;
                        AddLine(new[] { f.From, to }, c, 0.12f, 0.35f, 0.04f);
                        AddLine(new[] { f.From, to }, Color.white, 0.04f, 0.2f);
                        Burst(puffs, to, 8, WithAlpha(c, 0.8f), 1.2f, 0.25f, 0.4f);
                    }
                    else if (f.Kind == SchemaSystem.RicochetFx)
                    {
                        // A shot bouncing off the unit it hit (Accrual): a cyan tracer on to the next.
                        Vector3 from = actor != null ? Chest(actor) : f.From + Vector3.up * 1f;
                        Vector3 to = target != null ? Chest(target) : f.Center + Vector3.up * 1f;
                        AddLine(new[] { from, to }, BulletColor, 0.14f, 0.35f, 0.04f);
                        AddLine(new[] { from, to }, Color.white, 0.05f, 0.2f);
                        rings.Add(new RingFx { Center = actor != null ? actor.transform.position : f.From, From = 0.3f, To = 1.4f, Width = 0.08f, Life = 0.3f, Color = BulletColor, Segments = 6 });
                        Burst(sparks, from, 10, BulletColor, 3f, 0.08f, 0.25f);
                    }
                    else if (f.Kind == "splinters_burst")
                    {
                        // Splinters bursting out of an Unraveled unit: shards flying out and a pale flash.
                        Vector3 at = target != null ? Chest(target) : f.Center + Vector3.up * 1f;
                        int n = Mathf.Clamp(Mathf.RoundToInt(f.Radius), 1, 12);
                        for (int i = 0; i < n; i++)
                        {
                            Vector3 dir = SplinterDirection(i);
                            AddLine(new[] { at, at + dir * 1.6f }, SplinterColor, 0.07f, 0.35f, 0.01f);
                        }
                        Burst(sparks, at, 12 + 4 * n, SplinterColor, 6f, 0.1f, 0.4f);
                        if (target != null) AddText(Head(target) + Vector3.up * 1f, GameText.Format("float.splinters", "SPLINTERS x{0}", n), SplinterColor, 20f);
                    }
                    else if (f.Kind == "unmade")
                    {
                        // Mark of the Unmaker on a target at three marks: a thick dark-violet beam, a collapsing ring and the word.
                        var c = new Color(0.75f, 0.2f, 0.9f);
                        Vector3 from = actor != null ? Chest(actor) : f.From + Vector3.up * 1f;
                        Vector3 to = target != null ? Chest(target) : f.Center + Vector3.up * 1f;
                        AddLine(new[] { from, to }, c, 0.32f, 0.5f, 0.06f);
                        AddLine(new[] { from, to }, Color.white, 0.1f, 0.3f);
                        rings.Add(new RingFx { Center = f.Center, From = 2.4f, To = 0.2f, Width = 0.14f, Life = 0.5f, Color = c, Segments = 6 });
                        rings.Add(new RingFx { Center = f.Center, From = 0.2f, To = 2f, Width = 0.08f, Life = 0.4f, Color = Color.white, Segments = 6 });
                        Burst(sparks, to, 30, c, 5f, 0.14f, 0.5f);
                        if (target != null) { AddText(Head(target) + Vector3.up * 0.8f, GameText.Get("float.unmade", "UNMADE"), c, 22f); flashes[target] = 0.25f; }
                    }
                    break;
                }
                case TacticsGame.Core.EventType.ChannelStarted:
                {
                    // A channel that links to another unit: a beam (its look is a Beam) or a tether between them while it lasts.
                    var ch = (ChannelInfo)evt.Payload;
                    ActionDefinition beamDef;
                    // A redirectable channel (Soulseeker): its bullet rides in the target, marked until the channel ends.
                    if (evt.TargetId != null && defs.TryGetValue(ch.ActionId ?? "", out beamDef) && ActionBehaviors.Get(beamDef.BehaviorId) is IRedirectable) bullets[evt.ActorId] = evt.TargetId;
                    ShowChannelWindup(evt, ch);
                    if (evt.TargetId != null && evt.TargetId != evt.ActorId && !ch.LandsAfter && defs.TryGetValue(ch.ActionId ?? "", out beamDef) && (IsBeam(beamDef) || ActionBehaviors.Get(beamDef.BehaviorId).ChannelLinks))
                        beams[evt.ActorId] = new KeyValuePair<string, string>(evt.TargetId, ch.ActionId);
                    break;
                }
                case TacticsGame.Core.EventType.ChannelEnded:
                    if (evt.ActorId != null) { beams.Remove(evt.ActorId); glimpses.Remove(evt.ActorId); }
                    var over = (ChannelInfo)evt.Payload;
                    if (over.Broken || !over.LandsAfter) windups.RemoveAll(x => x.ActorId == evt.ActorId && x.Def.Id == over.ActionId);   // else it lands next: ActionResolved takes it off
                    if (over.Broken && over.LandsAfter && actor != null)
                    {
                        Burst(sparks, Chest(actor), 14, new Color(0.75f, 0.75f, 0.8f), 3f, 0.12f, 0.4f);
                        AddText(Head(actor) + Vector3.up * 0.4f, GameText.Get("float.interrupted", "INTERRUPTED"), new Color(0.8f, 0.8f, 0.85f), 18f);
                    }
                    if (evt.ActorId != null) bullets.Remove(evt.ActorId);
                    break;
                case TacticsGame.Core.EventType.AuraEnded:
                {
                    DomeFx d;
                    string id = (string)evt.Payload;
                    if (domes.TryGetValue(id, out d) && (actor != null || d.Anchored))
                        rings.Add(new RingFx { Center = d.Anchored ? d.Center : actor.transform.position, From = d.Radius, To = d.Radius * 1.2f, Width = 0.08f, Life = 0.35f, Color = DomeColor(d.ActionId), Segments = 48 });
                    domes.Remove(id);
                    break;
                }
                case TacticsGame.Core.EventType.HitRedirected:
                {
                    // The dome's owner pulls the hit off the one sheltering: a bright bent line from them to it, and a flare.
                    if (actor == null || target == null) break;
                    var c = StatusDisplay.Get(StatusIds.Sheltered).Color;   // the look of being sheltered by it
                    Vector3 from = Chest(target), to = Chest(actor), mid = (from + to) * 0.5f + Vector3.up * 0.8f;
                    AddLine(new[] { from, mid, to }, c, 0.09f, 0.35f, 0.04f);
                    Burst(sparks, from, 14, c, 3f, 0.1f, 0.35f);
                    rings.Add(new RingFx { Center = actor.transform.position, From = 1.4f, To = 0.5f, Width = 0.1f, Life = 0.3f, Color = c, Segments = 6 });
                    AddText(Head(actor) + Vector3.up * 0.5f, GameText.Get("float.intercept", "INTERCEPT"), c, 16f);
                    break;
                }
                case TacticsGame.Core.EventType.AerialSlamEnded:
                {
                    if ((bool)evt.Payload || target == null) break;   // knocked out of the air: the falls play it
                    var slam = new Color(1f, 0.55f, 0.2f);
                    Burst(puffs, target.transform.position + Vector3.up * 0.2f, 24, new Color(0.75f, 0.65f, 0.5f, 0.7f), 3.5f, 0.6f, 0.8f);
                    Burst(sparks, target.transform.position + Vector3.up * 0.3f, 26, slam, 6f, 0.14f, 0.45f);
                    rings.Add(new RingFx { Center = target.transform.position, From = 0.3f, To = 3.2f, Width = 0.2f, Life = 0.45f, Color = slam });
                    AddText(Head(target) + Vector3.up * 0.4f, GameText.Get("float.slam", "SLAM!"), slam, 24f);
                    break;
                }
                case TacticsGame.Core.EventType.Unravel:
                    if (target == null) break;
                    if (Inked)
                    {
                        // Coming apart: a violet ink burst, shards every way, light.
                        var v = new Color(0.8f, 0.4f, 1f);
                        VfxKit.Burst(splats, Chest(target), 1, v, 0f, 2.6f, 0.6f);
                        VfxKit.Burst(shards, Chest(target), 16, v, 8f, 0.22f, 0.55f, Vector3.up * 2f);
                        Rays(Chest(target), v, 3.2f, 0.4f);
                    }
                    Burst(sparks, Chest(target), 40, new Color(0.8f, 0.4f, 1f), 8f, 0.18f, 0.6f);
                    Burst(puffs, Chest(target), 16, new Color(0.6f, 0.3f, 0.9f, 0.6f), 1.5f, 0.7f, 0.9f);
                    rings.Add(new RingFx { Center = target.transform.position, From = 0.3f, To = 3f, Width = 0.18f, Life = 0.5f, Color = new Color(0.8f, 0.4f, 1f) });
                    AddText(Head(target) + Vector3.up * 0.4f, GameText.Get("float.unraveled", "UNRAVELED!"), new Color(0.85f, 0.5f, 1f), 26f);
                    break;
                case TacticsGame.Core.EventType.Heal:
                    if (target == null) break;
                    Burst(puffs, target.transform.position + Vector3.up * 0.4f, 16, new Color(0.4f, 1f, 0.5f, 0.8f), 1f, 0.25f, 0.9f, Vector3.up * 1.5f);
                    AddText(Head(target), "+" + ((float)evt.Payload).ToString("0"), new Color(0.4f, 1f, 0.5f), 20f);
                    break;
                case TacticsGame.Core.EventType.StatusApplied:
                {
                    var id = (string)evt.Payload;
                    if (target == null || id == null) break;
                    HashSet<string> set;
                    if (!statuses.TryGetValue(evt.TargetId, out set)) statuses[evt.TargetId] = set = new HashSet<string>();
                    set.Add(id);
                    var entry = StatusCatalog.Of(id);
                    if (entry != null && entry.Tether && evt.ActorId != null && evt.ActorId != evt.TargetId)
                    {
                        links.RemoveAll(l => l.StatusId == id && l.ToId == evt.TargetId);   // applied again: from whoever holds it now
                        links.Add(new LinkFx { FromId = evt.ActorId, ToId = evt.TargetId, Color = StatusDisplay.Get(id).Color, StatusId = id });
                    }
                    StatusDisplay.Look look;
                    if (StatusDisplay.TryGet(id, out look) && look.Word != null)
                    {
                        AddText(Head(target) + Vector3.up * 0.6f, look.Word, look.Color, 14f);
                        Burst(puffs, target.transform.position + Vector3.up * 0.3f, 10, WithAlpha(look.Color, 0.7f), 0.6f, 0.25f, 0.7f, Vector3.up * 1.2f);
                    }
                    if (id == StatusIds.GuardBroken) GuardShatter(target);
                    break;
                }
                case TacticsGame.Core.EventType.StatusStacks:
                {
                    // A chain grew (Flowing Death): its count pops over the unit.
                    var st = (StatusStacksInfo)evt.Payload;
                    if (st.Id == StatusIds.Blocking)   // Transcended: all round (not a count of anything)
                    {
                        if (st.Stacks >= BlockBehavior.TranscendedGuard) RaisePrism(evt.ActorId, evt.SimTime);
                        break;
                    }
                    if (st.Id == StatusIds.Splinter && evt.ActorId != null) splinters[evt.ActorId] = st.Stacks;   // drawn lodged in it (DrawSplinters)
                    if (st.Id == StatusIds.Sparks && evt.ActorId != null)
                    {
                        SparkCloud cloud;
                        if (!sparkClouds.TryGetValue(evt.ActorId, out cloud)) sparkClouds[evt.ActorId] = cloud = new SparkCloud();
                        cloud.Count = st.Stacks;   // drawn orbiting it (DrawSparkClouds)
                        break;   // no "SPARKS xN" popup each time one fires
                    }
                    if (actor == null || st.Stacks < 2) break;
                    var look = StatusDisplay.Get(st.Id);
                    AddText(Head(actor) + Vector3.up * 0.9f, StatusDisplay.NameOf(st.Id).ToUpperInvariant() + " x" + st.Stacks, look.Color, 15f + Mathf.Min(8f, st.Stacks));
                    break;
                }
                case TacticsGame.Core.EventType.StatusExpired:
                {
                    HashSet<string> set;
                    if (evt.ActorId != null && statuses.TryGetValue(evt.ActorId, out set)) set.Remove((string)evt.Payload);
                    links.RemoveAll(l => l.StatusId != null && l.StatusId == (string)evt.Payload && l.ToId == evt.ActorId);
                    if (evt.ActorId != null && (string)evt.Payload == StatusIds.Splinter) splinters.Remove(evt.ActorId);
                    if (evt.ActorId != null && (string)evt.Payload == StatusIds.Sparks) sparkClouds.Remove(evt.ActorId);
                    break;
                }
                case TacticsGame.Core.EventType.SpeedChanged:
                {
                    // A windup or charge sped up or slowed down: its marker carries on from where it is, toward the new end.
                    var s = (SpeedInfo)evt.Payload;
                    if (s.WindupEndsAt >= 0f)
                        foreach (var w in windups) if (w.ActorId == evt.ActorId) Retime(w, evt.SimTime, s.WindupEndsAt);
                    Windup ch;
                    if (s.ChargeFullAt >= 0f && charges.TryGetValue(evt.ActorId ?? "", out ch)) Retime(ch, evt.SimTime, s.ChargeFullAt);
                    break;
                }
                case TacticsGame.Core.EventType.ChargeStarted:
                {
                    var c = (ChargeInfo)evt.Payload;
                    ActionDefinition cd;
                    if (actor != null && defs.TryGetValue(c.ActionId, out cd)) charges[evt.ActorId] = new Windup { Def = cd, ActorId = evt.ActorId, Start = evt.SimTime, Duration = Mathf.Max(0.01f, c.MaxSeconds) };
                    break;
                }
                case TacticsGame.Core.EventType.QueuedActionChanged:
                    if (evt.TargetId == null) orders.Remove(evt.ActorId);
                    else orders[evt.ActorId] = new KeyValuePair<string, QueuedActionInfo>(evt.TargetId, (QueuedActionInfo)evt.Payload);
                    break;
                case TacticsGame.Core.EventType.TrapPlaced:
                {
                    var t = (TrapInfo)evt.Payload;
                    Burst(puffs, t.Position + Vector3.up * 0.1f, 8, new Color(0.7f, 0.7f, 0.7f, 0.6f), 0.8f, 0.3f, 0.5f);
                    break;
                }
                case TacticsGame.Core.EventType.TrapTriggered:
                    if (target == null) break;
                    rings.Add(new RingFx { Center = target.transform.position, From = 1.4f, To = 0.3f, Width = 0.12f, Life = 0.35f, Color = new Color(0.4f, 0.85f, 1f) });
                    Burst(sparks, target.transform.position + Vector3.up * 0.3f, 18, new Color(0.5f, 0.9f, 1f), 4f, 0.1f, 0.35f);
                    AddText(Head(target) + Vector3.up * 0.3f, GameText.Get("float.snared", "SNARED"), new Color(0.5f, 0.9f, 1f), 18f);
                    break;
                case TacticsGame.Core.EventType.UnitReady:
                    stunned.Remove(evt.ActorId);   // free to act: the stun is over, however long it was held
                    break;
                case TacticsGame.Core.EventType.Death:
                    if (target == null) break;
                    windups.RemoveAll(x => x.ActorId == evt.TargetId);
                    charges.Remove(evt.TargetId);
                    EndRush(evt.TargetId);
                    shields.Remove(evt.TargetId);
                    statuses.Remove(evt.TargetId);
                    splinters.Remove(evt.TargetId);
                    orders.Remove(evt.TargetId);
                    stunned.Remove(evt.TargetId);
                    if (Inked)
                    {
                        // Down: black ink thrown up and out with crimson edges, and a stain left on the ground.
                        VfxKit.Burst(shards, Chest(target), 16, InkEdge, 7f, 0.24f, 0.7f, Vector3.up * 3f);
                        VfxKit.Burst(splats, Chest(target), 1, InkEdge, 0f, 2.2f, 0.5f);
                        VfxKit.Burst(stains, target.transform.position + Vector3.up * 0.05f, 1, InkEdge, 0f, 2.4f, 3f);
                        Rays(Chest(target), new Color(1f, 0.35f, 0.25f), 2.6f, 0.35f);
                    }
                    Burst(sparks, Chest(target), Inked ? 14 : 34, new Color(1f, 0.3f, 0.2f), 6f, 0.15f, 0.6f);
                    Burst(puffs, target.transform.position + Vector3.up * 0.5f, 22, new Color(0.25f, 0.22f, 0.22f, 0.8f), 1.6f, 0.8f, 1.1f);
                    if (MakinaLooks.Has(target)) AddText(Head(target) + Vector3.up * 0.4f, GameText.Get("float.broken", "BROKEN"), new Color(0.7f, 0.85f, 1f), 24f);   // a Makina bursts apart (UnitView.PlayDeath)
                    else AddText(Head(target) + Vector3.up * 0.4f, GameText.Get("float.down", "DOWN"), new Color(1f, 0.35f, 0.3f), 24f);
                    if (evt.Payload is DeathInfo && ((DeathInfo)evt.Payload).Team != Team.Player && !MakinaLooks.Has(target))
                        corpses.Add(new CorpseFx { UnitId = evt.TargetId, At = evt.SimTime + UnitView.CorpseSeconds });   // its body crumbles to dust (UnitView)
                    break;
            }
        }

        /// <summary>
        /// The point a cover-stopped shot from this resolve strikes (MissInfo.HitCover), found by looking ahead in the
        /// already-simulated timeline: the miss comes a few events after the resolve, at the same sim time.
        /// </summary>
        private Vector3? CoverHit(TimelineEvent resolved)
        {
            var events = Director != null && Director.Timeline != null ? Director.Timeline.Events : null;
            int i = resolved.Sequence;
            if (events == null || i < 0 || i >= events.Count || events[i].Sequence != resolved.Sequence) return null;
            for (i++; i < events.Count && events[i].SimTime <= resolved.SimTime + 1e-4f; i++)
            {
                var e = events[i];
                if (e.Type != TacticsGame.Core.EventType.Miss || e.ActorId != resolved.ActorId) continue;
                var m = (MissInfo)e.Payload;
                if (m.HitCover) return m.CoverPoint;
            }
            return null;
        }

        /// <summary>blockedAt: the shot was stopped by cover there (MissInfo.HitCover), so it flies into the cover instead.</summary>
        /// <param name="reach">The user's range (x) and radius (y) for it as it started; 0 falls back to the definition's.</param>
        /// <summary>Behaviors whose landing is drawn by their own AbilityFx (PlayHowl), so PlayResolve draws nothing for them.</summary>
        private static readonly HashSet<string> OwnResolveFx = new HashSet<string> { "howl", "projectile_shot", "fray" };   // their own look: the howl wave; the shot itself (Divulge, Fray The Mind)

        private void PlayResolve(ActionDefinition def, UnitView actor, UnitView target, Vector3 targetPos, Vector3? blockedAt = null, Vector2 reach = default(Vector2))
        {
            if (OwnResolveFx.Contains(def.BehaviorId)) return;
            float range = RangeOr(reach.x, def), areaRadius = RadiusOr(reach.y, def);
            var s = StyleFor(def);
            Vector3 origin = Chest(actor);
            Vector3 aimAt = blockedAt ?? (target != null ? Chest(target) : targetPos + Vector3.up * 1f);
            Vector3 dir = Flat(aimAt - origin);
            if (dir.sqrMagnitude < 1e-4f) dir = actor.transform.forward;
            dir.Normalize();

            switch (s.Kind)
            {
                case VfxKind.Tracer:
                {
                    Vector3 muzzle = origin + dir * 0.5f + Vector3.up * 0.2f;
                    Vector3 end = s.Pierce && blockedAt == null ? aimAt + (aimAt - muzzle).normalized * 6f : aimAt;
                    bool big = s.Width >= 0.09f;
                    if (Inked)
                    {
                        // A brushed streak of light over a dark trail, and a flash of rays at the muzzle.
                        InkStroke(new[] { muzzle, end }, s.Color, Mathf.Max(0.1f, s.Width * 1.3f), big ? 0.4f : 0.22f);
                        Rays(muzzle, s.Color, big ? 1.4f : 0.7f, 0.15f);
                        if (big) AddLine(new[] { muzzle, end }, new Color(0.8f, 0.8f, 0.8f, 0.35f), s.Width * 0.6f, 1.2f);
                        Burst(sparks, muzzle, big ? 8 : 4, Color.Lerp(s.Color, Color.white, 0.5f), 3f, 0.08f, 0.15f, dir * 1.5f);
                        break;
                    }
                    AddLine(new[] { muzzle, end }, s.Color, s.Width, big ? 0.35f : 0.15f, s.Width * 0.3f);
                    if (big) AddLine(new[] { muzzle, end }, new Color(0.8f, 0.8f, 0.8f, 0.35f), s.Width * 0.6f, 1.2f);   // lingering smoke trail
                    Burst(sparks, muzzle, big ? 14 : 6, Color.Lerp(s.Color, Color.white, 0.5f), 3f, 0.08f, 0.15f, dir * 1.5f);
                    break;
                }
                case VfxKind.Bolt:
                {
                    if (Inked)
                    {
                        InkStroke(Zigzag(origin + dir * 0.4f, aimAt, 8, 0.3f), s.Color, s.Width * 1.4f, 0.25f);
                        AddStroke(Zigzag(origin + dir * 0.4f, aimAt, 10, 0.4f), s.Color, s.Width * 0.6f, 0.18f, s.Width * 0.2f, VfxKit.Mode.Glow);
                        Rays(aimAt, s.Color, 1f, 0.18f);
                        Burst(sparks, aimAt, 6, s.Color, 4f, 0.08f, 0.25f);
                        break;
                    }
                    for (int k = 0; k < 2; k++) AddLine(Zigzag(origin + dir * 0.4f, aimAt, 8, 0.3f), s.Color, s.Width, 0.2f, s.Width * 0.5f);
                    Burst(sparks, aimAt, 10, s.Color, 4f, 0.08f, 0.25f);
                    break;
                }
                case VfxKind.Slash:
                {
                    // A run of quick strikes (A Thousand Cuts, Mesmerize's counter, Flowing Death): each cut in the run comes
                    // from its own angle, sweeping the other way, so they read as separate hits. The first is the plain one.
                    var cut = SlashCuts[SlashInRun(actor.UnitId) % SlashCuts.Length];
                    float dist = target != null ? Vector3.Distance(Flat(actor.transform.position), Flat(target.transform.position)) : 1.5f;
                    float radius = Mathf.Clamp(dist * 0.9f, 1.1f, 2.4f) * cut.Radius;
                    var pts = new Vector3[14];
                    for (int i = 0; i < pts.Length; i++)
                    {
                        float t = i / (pts.Length - 1f);
                        float k = cut.Reverse ? 1f - t : t;
                        Vector3 d = Quaternion.Euler(0f, cut.Yaw + Mathf.Lerp(-cut.Span, cut.Span, k), 0f) * dir;
                        pts[i] = actor.transform.position + d * radius + Vector3.up * Mathf.Lerp(cut.From, cut.To, k);
                    }
                    Color sc = Color.Lerp(s.Color, Color.white, cut.Brighten);
                    if (Inked)
                    {
                        // An ink crescent with a light edge, flecks of ink flung off its middle along the cut.
                        InkStroke(pts, sc, s.Width * 1.5f, 0.32f, true);
                        Vector3 tangent = pts[pts.Length / 2 + 1] - pts[pts.Length / 2 - 1];
                        VfxKit.Spray(shards, pts[pts.Length / 2], tangent, 25f, 3, sc, 6f, 0.1f, 0.25f);
                        break;
                    }
                    AddLine(pts, sc, s.Width, 0.28f, 0.01f, true);
                    if (cut.Brighten > 0f) Burst(sparks, pts[pts.Length / 2], 5, sc, 3f, 0.06f, 0.2f);
                    break;
                }
                case VfxKind.Beam:
                {
                    // Follows the sim's line: from the caster up or down to the aimed elevation, then level, at chest height.
                    Vector3 feet = actor.transform.position, lift = origin - feet;
                    float aimDist = Mathf.Min(Flat(targetPos - feet).magnitude, range);
                    var beam = new[] { origin, LinePoint(def, feet, targetPos, dir, aimDist) + lift, LinePoint(def, feet, targetPos, dir, range) + lift };
                    float w = Mathf.Max(0.2f, def.LineWidth * 0.6f);
                    if (Inked)
                    {
                        InkStroke(beam, s.Color, w * 0.6f, 0.5f);
                        AddStroke(beam, Color.white, w * 0.2f, 0.3f, w * 0.1f, VfxKit.Mode.Glow);
                        Rays(origin, s.Color, 1.6f, 0.25f);
                    }
                    else
                    {
                        AddLine(beam, WithAlpha(s.Color, 0.7f), w, 0.5f, w * 0.6f);
                        AddLine(beam, Color.white, w * 0.25f, 0.3f, w * 0.15f);
                    }
                    for (float m = 1f; m < range; m += 1.2f)
                        Burst(puffs, LinePoint(def, feet, targetPos, dir, m) + lift, 2, WithAlpha(s.Color, 0.6f), 0.6f, 0.4f, 0.6f);
                    break;
                }
                case VfxKind.Shockwave:
                {
                    Vector3 center = def.Shape == AreaShape.Circle && def.Targeting != TargetType.Self ? targetPos : (target != null ? target.transform.position : actor.transform.position);
                    float r = areaRadius > 0f ? areaRadius : 2f;
                    rings.Add(new RingFx { Center = center, From = 0.2f, To = r, Width = s.Width, Life = 0.45f, Color = s.Color, Segments = 56 });
                    rings.Add(new RingFx { Center = center, From = 0.1f, To = r * 0.6f, Width = s.Width * 0.6f, Life = 0.35f, Color = Color.white, Segments = 40 });
                    if (Inked)
                    {
                        // A bright wave over the painted one, ink thrown out along the ground with it, and a splash where it began.
                        BrushRing(center, 0.3f, r, 0.4f, Color.Lerp(s.Color, Color.white, 0.3f), VfxKit.Mode.Glow);
                        for (int i = 0; i < 12; i++)
                        {
                            float a = i * Mathf.PI * 2f / 12f + Random.Range(-0.2f, 0.2f);
                            Vector3 rim = new Vector3(Mathf.Cos(a), 0.15f, Mathf.Sin(a));
                            VfxKit.Spray(shards, center + Vector3.up * 0.3f, rim, 10f, 1, s.Color, r * 2.2f, 0.22f, 0.4f);
                        }
                        VfxKit.Burst(stains, center + Vector3.up * 0.05f, 1, s.Color, 0f, Mathf.Min(r * 1.2f, 4f), 0.9f);
                    }
                    for (int i = 0; i < 20; i++)
                    {
                        float a = i * Mathf.PI * 2f / 20f;
                        Vector3 rim = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                        Burst(puffs, center + rim * r * 0.8f + Vector3.up * 0.2f, 1, new Color(0.7f, 0.65f, 0.55f, 0.6f), 1f, 0.5f, 0.6f, rim);
                    }
                    break;
                }
                case VfxKind.Chain:
                {
                    if (Inked) InkStroke(Zigzag(origin, aimAt, 16, 0.08f), s.Color, s.Width, 0.5f);
                    else AddLine(Zigzag(origin, aimAt, 16, 0.08f), s.Color, s.Width, 0.5f, s.Width);
                    Burst(sparks, aimAt, 8, Color.white, 3f, 0.08f, 0.2f);
                    break;
                }
                case VfxKind.Heal:
                {
                    var on = target != null ? target : actor;
                    rings.Add(new RingFx { Center = on.transform.position, From = 0.2f, To = 1.4f, Width = 0.08f, Life = 0.5f, Color = s.Color });
                    if (Inked)
                    {
                        // A halo settling over the head, and light rising.
                        decals.Add(new DecalFx { Tex = VfxKit.Tex.Halo, Mode = VfxKit.Mode.Glow, Pos = Head(on) + Vector3.up * 0.2f, From = 0.7f, To = 0.4f, Life = 0.7f, Color = s.Color });
                        Burst(sparks, on.transform.position + Vector3.up * 0.3f, 12, s.Color, 0.6f, 0.08f, 0.8f, Vector3.up * 2.5f);
                    }
                    break;
                }
                case VfxKind.Buff:
                    rings.Add(new RingFx { Center = actor.transform.position, From = 0.3f, To = 1.4f, Width = 0.1f, Life = 0.45f, Color = s.Color });
                    Burst(puffs, actor.transform.position + Vector3.up * 0.2f, 14, WithAlpha(s.Color, 0.7f), 0.6f, 0.3f, 0.8f, Vector3.up * 2f);
                    if (Inked)
                    {
                        // A sigil flaring under the unit, light rising off it.
                        Sigil(actor.transform.position, 0.6f, 1.4f, 0.5f, s.Color, 90f);
                        Burst(sparks, actor.transform.position + Vector3.up * 0.2f, 10, s.Color, 0.5f, 0.07f, 0.6f, Vector3.up * 3f);
                    }
                    break;
                case VfxKind.Lob:
                {
                    var pts = new Vector3[16];
                    Vector3 a = origin, b = targetPos + Vector3.up * 0.1f;
                    for (int i = 0; i < pts.Length; i++)
                    {
                        float t = i / (pts.Length - 1f);
                        pts[i] = Vector3.Lerp(a, b, t) + Vector3.up * (4f * t * (1f - t) * 2f);
                    }
                    if (Inked) InkStroke(pts, s.Color, 0.06f, 0.45f, true);
                    else AddLine(pts, s.Color, 0.05f, 0.45f, 0.05f, true);
                    break;
                }
            }
        }

        private struct Cut
        {
            public float From, To, Span, Yaw, Radius, Brighten; public bool Reverse;
            public Cut(float from, float to, float span, float yaw, float radius, float brighten, bool reverse)
            {
                From = from; To = to; Span = span; Yaw = yaw; Radius = radius; Brighten = brighten; Reverse = reverse;
            }
        }

        /// <summary>Slash arcs for strikes in a run, in order (heights at the ends of the arc, half its sweep in degrees, a
        /// turn off the aim, a radius scale, a brightening, and whether it sweeps right to left). The first is the plain one.</summary>
        private static readonly Cut[] SlashCuts =
        {
            new Cut(1.6f, 0.7f, 70f, 0f, 1f, 0f, false),      // high to low
            new Cut(0.6f, 1.5f, 60f, 12f, 0.9f, 0.15f, true),  // rising backhand
            new Cut(1.15f, 1.05f, 80f, -10f, 1.1f, 0.05f, false),   // flat sweep
            new Cut(1.8f, 0.4f, 45f, 20f, 0.95f, 0.25f, true), // steep chop
            new Cut(0.5f, 1.7f, 55f, -18f, 1f, 0.1f, false),   // uppercut
            new Cut(1.3f, 0.9f, 75f, 6f, 1.05f, 0.2f, true),   // wide return
        };

        private const float SlashRunSeconds = 1.2f;   // slashes this close together count as one run
        private readonly Dictionary<string, int> slashRun = new Dictionary<string, int>();
        private readonly Dictionary<string, float> slashAt = new Dictionary<string, float>();

        /// <summary>Which strike of its current run this slash of 'actorId' is (0 = the first).</summary>
        private int SlashInRun(string actorId)
        {
            float last; int n;
            n = slashAt.TryGetValue(actorId ?? "", out last) && Clock - last < SlashRunSeconds && Clock >= last && slashRun.TryGetValue(actorId ?? "", out n) ? n + 1 : 0;
            slashRun[actorId ?? ""] = n;
            slashAt[actorId ?? ""] = Clock;
            return n;
        }

        private static Style StyleFor(ActionDefinition def)
        {
            var v = def.Visuals;
            if (v != null && v.IsSet) return new Style(v.Kind, v.Color, v.Width, v.Pierce);
            Color c = def.Impact == ImpactType.Heavy ? HeavyColor : LightColor;
            float w = def.Impact == ImpactType.Heavy ? 0.14f : 0.07f;
            if (def.BehaviorId == "trap") return new Style(VfxKind.Lob, c);
            if (def.Shape == AreaShape.Line) return new Style(VfxKind.Beam, c, w);
            if (def.Shape == AreaShape.Circle) return new Style(VfxKind.Shockwave, c, w);
            if (def.Heal > 0f) return new Style(VfxKind.Heal, new Color(0.35f, 1f, 0.5f));
            if (def.Targeting == TargetType.Self) return new Style(VfxKind.Buff, c);
            if (def.Displace == DisplaceMode.TowardSource) return new Style(VfxKind.Chain, c);
            return new Style(def.IsRanged ? VfxKind.Tracer : VfxKind.Slash, c, w);
        }

        // ------------------------------------------------------------------ per frame

        // ---- Deliverance

        private static readonly Color PerplexityA = new Color(1f, 0.3f, 0.85f), PerplexityB = new Color(0.3f, 1f, 0.9f);

        /// <summary>
        /// PERPLEXITY, unlike any other status: three broken rings tilted every which way, turning against each other around
        /// the body and flickering between magenta and cyan, with a crack of light above the head that keeps re-forming.
        /// </summary>
        private void DrawPerplexity(UnitView view, float now)
        {
            Vector3 c = Chest(view);
            for (int ring = 0; ring < 3; ring++)
            {
                float spin = now * (ring == 1 ? -2.3f : 1.7f + ring * 0.6f);
                var tilt = Quaternion.Euler(35f + ring * 50f, ring * 70f + now * 20f, ring * 25f);
                float radius = 0.65f + ring * 0.12f;
                Color col = ((int)(now * 6f + ring) % 2 == 0) ? PerplexityA : PerplexityB;
                // Each ring is four arcs with gaps between: broken, like a thought that doesn't close.
                for (int arc = 0; arc < 4; arc++)
                {
                    var pts = new Vector3[7];
                    for (int i = 0; i < 7; i++)
                    {
                        float a = spin + arc * Mathf.PI / 2f + i * (Mathf.PI / 2f * 0.7f) / 6f;
                        pts[i] = c + tilt * new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
                    }
                    markers.Line(pts, WithAlpha(col, 0.9f), WithAlpha(col, 0.4f), 0.04f, 0.02f);
                }
            }
            // The crack above the head: a jagged line whose kinks jump every few frames.
            Vector3 top = Head(view) + Vector3.up * 0.55f;
            int seed = (int)(now * 8f);
            var crack = new Vector3[5];
            for (int i = 0; i < 5; i++)
            {
                float jx = Mathf.Sin(seed * 12.9898f + i * 78.233f) * 0.12f, jz = Mathf.Cos(seed * 4.1414f + i * 3.7f) * 0.08f;
                crack[i] = top + new Vector3(-0.3f + i * 0.15f + jz, (i % 2 == 0 ? 0.1f : -0.1f) + jx, 0f);
            }
            markers.Line(crack, PerplexityA, PerplexityB, 0.05f, 0.05f);
        }

        // Lasting links between units, a tether each; a unit can have several. SOUL LINK's, from LinkOn until LinkOff, and those
        // of a status that tethers its holder to whoever put it there (StatusCatalog.Entry.Tether: Beckon), while it lasts.
        private struct LinkFx { public string FromId, ToId; public Color Color; public string StatusId; }
        private readonly List<LinkFx> links = new List<LinkFx>();

        // The ground territorial units guard (TerritoryRules), by unit.
        private struct TerritoryFx { public string CentreId; public TerritoryInfo Info; }
        private readonly Dictionary<string, TerritoryFx> territories = new Dictionary<string, TerritoryFx>();

        private void DrawLinks()
        {
            foreach (var l in links)
            {
                var from = Director.FindView(l.FromId);
                var to = Director.FindView(l.ToId);
                if (from != null && to != null && !from.IsDead && !to.IsDead) DrawTether(Chest(from), Chest(to), WithAlpha(l.Color, 0.6f), Clock);
            }
        }

        /// <summary>The edge of the ground each territorial unit guards, as far as it reaches now (the tactical view has it too).</summary>
        private void DrawTerritories()
        {
            foreach (var pair in territories)
            {
                var centre = Director.FindView(pair.Value.CentreId);
                if (centre == null) continue;
                float radius = pair.Value.Info.Radius + pair.Value.Info.Growth * Clock;
                Vector3 at = centre.transform.position + Vector3.up * 0.08f;
                Color c = TeamColor(TeamOf(pair.Key));
                markers.Circle(at, radius, WithAlpha(c, 0.75f), 0.1f, 96);
                markers.Circle(at, radius - 0.3f, WithAlpha(c, 0.3f), 0.05f, 96);
            }
        }

        // You.'s chains: per chained unit, its anchor and the chain's length (from "chain_on" / "chain_off" AbilityFx).
        private struct ChainFx { public string AnchorId; public float Length; public Color Color; }
        private readonly Dictionary<string, ChainFx> chains = new Dictionary<string, ChainFx>();
        private static readonly Color ChainTautColor = new Color(1f, 0.35f, 0.25f);

        /// <summary>Each chain as a tether from its anchor; it reddens as it is pulled toward its length (about to snap).</summary>
        private void DrawChains()
        {
            foreach (var kv in chains)
            {
                var held = Director.FindView(kv.Key);
                var anchor = Director.FindView(kv.Value.AnchorId);
                if (held == null || anchor == null) continue;
                float stretch = kv.Value.Length > 0f ? Flat(held.transform.position - anchor.transform.position).magnitude / kv.Value.Length : 0f;
                DrawTether(Chest(anchor), Chest(held), Color.Lerp(kv.Value.Color, ChainTautColor, Mathf.InverseLerp(0.7f, 1f, stretch)), Clock);
            }
        }

        // Soulseeker's bullet: per channeling unit, the unit it is in now (from ChannelStarted and each "redirect" AbilityFx).
        private readonly Dictionary<string, string> bullets = new Dictionary<string, string>();
        private static readonly Color BulletColor = new Color(0.55f, 0.95f, 1f);

        /// <summary>A spinning hexagon at the feet of each unit a redirectable bullet is in (its label is drawn in OnGUI).</summary>
        private void DrawBullets()
        {
            foreach (var kv in bullets)
            {
                var view = Director != null ? Director.FindView(kv.Value) : null;
                if (view == null) continue;
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f);
                Vector3 p = view.transform.position + Vector3.up * 0.05f;
                markers.Circle(p, 0.95f + 0.1f * pulse, WithAlpha(BulletColor, 0.6f + 0.4f * pulse), 0.09f, 6);
                markers.Circle(p, 0.6f, WithAlpha(BulletColor, 0.35f), 0.04f, 24);
                markers.Segment(Head(view), Head(view) + Vector3.up * 1.1f, WithAlpha(BulletColor, 0.8f), 0.05f);
            }
        }

        // Splinters lodged in units: per unit, how many (from StatusStacks; gone when the status is).
        private readonly Dictionary<string, int> splinters = new Dictionary<string, int>();
        private static readonly Color SplinterColor = new Color(0.85f, 0.75f, 1f);

        /// <summary>The way splinter 'i' points out of a body: spread around it and tilted, the same each frame.</summary>
        private static Vector3 SplinterDirection(int i)
        {
            float ang = i * 2.39996f;   // the golden angle: any count spreads evenly
            float tilt = 0.35f * Mathf.Sin(i * 1.7f + 0.4f);
            return new Vector3(Mathf.Cos(ang), tilt, Mathf.Sin(ang)).normalized;
        }

        /// <summary>Each SPLINTER as a shard lodged in its unit: from inside the body out past it, at its own height and angle.</summary>
        private void DrawSplinters()
        {
            float now = Clock;
            foreach (var kv in splinters)
            {
                var view = Director != null ? Director.FindView(kv.Key) : null;
                if (view == null || kv.Value <= 0) continue;
                float h = HeightOf(view);
                for (int i = 0; i < kv.Value; i++)
                {
                    Vector3 dir = SplinterDirection(i);
                    Vector3 root = view.transform.position + Vector3.up * (h * (0.35f + 0.4f * Mathf.Repeat(i * 0.618f, 1f))) + dir * 0.1f;
                    float glint = 0.7f + 0.3f * Mathf.Sin(now * 3f + i);
                    markers.Segment(root, root + dir * 0.55f, WithAlpha(SplinterColor, glint), 0.05f);
                    markers.Segment(root + dir * 0.35f, root + dir * 0.6f, WithAlpha(Color.white, 0.6f * glint), 0.025f);
                }
            }
        }

        // Sparks (Scattersparks, Luminous Masses): per holder, how many and where its cloud is (from StatusStacks; gone with the status).
        private class SparkCloud { public int Count; public Vector3 Center; public bool Placed; }
        private readonly Dictionary<string, SparkCloud> sparkClouds = new Dictionary<string, SparkCloud>();
        private static readonly Color SparkColor = new Color(0.55f, 0.9f, 1f);

        /// <summary>
        /// Each holder's SPARKS as a cloud of small orbs orbiting above its shoulders. The cloud trails the unit with easing
        /// (it lags a moving unit and settles back), and each orb has its own tilted orbit, so the swarm reads as loose.
        /// When a spark fires, the count drops and its projectile takes over (CombatVfx draws it like any orb).
        /// </summary>
        private void DrawSparkClouds(float dt)
        {
            float now = Clock;
            foreach (var kv in sparkClouds)
            {
                var view = Director != null ? Director.FindView(kv.Key) : null;
                var cloud = kv.Value;
                if (view == null || cloud.Count <= 0) continue;
                Vector3 home = view.transform.position + Vector3.up * (HeightOf(view) * 0.8f);
                cloud.Center = cloud.Placed ? Vector3.Lerp(cloud.Center, home, 1f - Mathf.Exp(-6f * dt)) : home;
                cloud.Placed = true;
                for (int i = 0; i < cloud.Count; i++)
                {
                    float speed = 1.6f + 0.5f * Mathf.Repeat(i * 0.618f, 1f);
                    float ang = now * speed + i * 2.39996f;
                    float radius = 0.55f + 0.2f * Mathf.Sin(i * 1.3f + now * 0.7f);
                    Vector3 tilt = SplinterDirection(i + 7);   // a steady per-orb orbit plane
                    Vector3 axisA = Vector3.Cross(tilt, Vector3.up).sqrMagnitude > 1e-4f ? Vector3.Cross(tilt, Vector3.up).normalized : Vector3.right;
                    Vector3 axisB = Vector3.Cross(tilt, axisA).normalized;
                    Vector3 p = cloud.Center + (axisA * Mathf.Cos(ang) + axisB * Mathf.Sin(ang) * 0.6f) * radius;
                    float glow = 0.75f + 0.25f * Mathf.Sin(now * 9f + i * 2f);
                    markers.Circle(p, 0.07f, WithAlpha(SparkColor, glow), 0.07f, 8);
                    markers.Circle(p, 0.03f, WithAlpha(Color.white, glow), 0.04f, 6);
                }
                if (Chance(4f * Mathf.Min(cloud.Count, 10))) Burst(sparks, cloud.Center, 1, SparkColor, 1.2f, 0.05f, 0.25f);
            }
        }

        // Glimpse Of Infinity: per channeling unit, its beam (the "glimpse" AbilityFx: from, far end, half width) until the channel ends.
        private readonly Dictionary<string, FxInfo> glimpses = new Dictionary<string, FxInfo>();

        /// <summary>The Glimpse beam: a wide flickering band from the caster's chest to its fixed far end, through walls.</summary>
        private void DrawGlimpses()
        {
            float now = Clock;
            foreach (var kv in glimpses)
            {
                var f = kv.Value;
                Color c = DomeColor(f.ActionId);
                Vector3 from = f.From + Vector3.up * 1.1f, to = f.Center + Vector3.up * 1.1f;
                float flicker = 0.85f + 0.15f * Mathf.Sin(now * 37f);
                float width = Mathf.Max(0.3f, f.Radius * 2f);
                markers.Line(new[] { from, to }, WithAlpha(c, 0.35f * flicker), WithAlpha(c, 0.2f * flicker), width * flicker, width * flicker);
                markers.Line(new[] { from, to }, WithAlpha(Color.Lerp(c, Color.white, 0.5f), 0.95f), WithAlpha(Color.white, 0.8f), 0.35f * flicker, 0.3f * flicker);
                if (Chance(40f)) Burst(sparks, Vector3.Lerp(from, to, UnityEngine.Random.value), 2, Color.Lerp(c, Color.white, 0.4f), 3f, 0.08f, 0.25f);
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;   // scaled: effects freeze with the world while orders are given
            if (TacticalView.On)
            {
                // The tactical view: no effects (passing ones are dropped), only the targeting arrows and the weakpoints.
                lines.Clear(); rings.Clear(); SettleEchoes();
                foreach (var f in flashPool) f.Light.enabled = false;
                markers.Begin();
                if (Inked) kit.Begin();
                DrawTactical();
                markers.End();
                if (Inked) kit.End();
                UpdateTints(dt);
                return;
            }
            TickAccents(dt);
            markers.Begin();
            if (Inked) kit.Begin();
            DrawSplinters();
            DrawSparkClouds(dt);
            DrawGlimpses();
            DrawWindups();
            DrawCharges();
            DrawStatuses();
            DrawHover();
            DrawDomes();
            DrawBlastsAndBeams();
            DrawWalls();
            DrawFormShifts();
            DrawRushes(dt);
            DrawGuards();
            DrawBullets();
            DrawChains();
            DrawLinks();
            DrawTerritories();
            DrawWeakpoints();
            DrawCorpses();
            DrawProjectiles();

            for (int i = lines.Count - 1; i >= 0; i--)
            {
                var l = lines[i];
                int last = l.Points.Length - 1;
                if (l.Follow != null && Clock < l.FollowUntil) l.Points[last] = l.Follow.position + l.FollowOffset;   // still growing behind the unit
                else
                {
                    if (l.Follow != null || l.FollowUntil > 0f) { l.Points[last] = l.FollowEnd; l.Follow = null; l.FollowUntil = 0f; }
                    l.Age += dt;
                }
                if (l.Age >= l.Life) { lines.RemoveAt(i); continue; }
                float t = l.Age / l.Life;
                Vector3[] pts = l.Points;
                if (l.Sweep)
                {
                    // Reveal along the path over the first 40% of the life, like a blade arc.
                    int n = Mathf.Clamp(Mathf.CeilToInt(Mathf.Clamp01(t / 0.4f) * pts.Length), 2, pts.Length);
                    if (n < pts.Length) { pts = new Vector3[n]; System.Array.Copy(l.Points, pts, n); }
                }
                Color c = WithAlpha(l.Color, l.Color.a * (1f - t * t));
                if (l.Mode >= 0 && Inked) markers.Stroke(pts, c, WithAlpha(c, c.a * 0.6f), l.Width * (1f - t * 0.5f), l.EndWidth, kit.Material(VfxKit.Tex.Stroke, (VfxKit.Mode)l.Mode));
                else markers.Line(pts, c, WithAlpha(c, c.a * 0.6f), l.Width * (1f - t * 0.5f), l.EndWidth);
            }

            for (int i = rings.Count - 1; i >= 0; i--)
            {
                var r = rings[i];
                r.Age += dt;
                if (r.Age >= r.Life) { rings.RemoveAt(i); continue; }
                float t = r.Age / r.Life;
                float ease = 1f - (1f - t) * (1f - t);
                float radius = Mathf.Lerp(r.From, r.To, ease);
                // Round rings are painted brush rings; the shaped ones (a shield's hexagon, a grip's octagon) stay drawn.
                if (Inked && r.Segments > 8) kit.Decal(VfxKit.Tex.Ring, VfxKit.Mode.Paint, r.Center, radius * 2f / 0.86f, r.Age * 40f + r.Center.x * 37f, WithAlpha(r.Color, 1f - t));
                else markers.Circle(r.Center, radius, WithAlpha(r.Color, 1f - t), r.Width * (1f - t * 0.5f), r.Segments);
            }
            DrawInk(dt);
            markers.End();
            if (Inked) kit.End();

            // Combat text fades on real time, so it doesn't hang on screen while the world is held for orders.
            for (int i = texts.Count - 1; i >= 0; i--)
            {
                texts[i].Age += Time.unscaledDeltaTime;
                if (texts[i].Age >= texts[i].Life) texts.RemoveAt(i);
            }

            UpdateTints(dt);
        }

        /// <summary>A dome's colour: its ability's Visuals colour, or white.</summary>
        [Tooltip("Temperance's explosions (they have no ability asset of their own to give a colour).")]
        public Color TemperanceBlastColor = new Color(1f, 0.8f, 0.3f);

        private Color DomeColor(string actionId)
        {
            if (actionId == TemperanceSystem.BlastId) return TemperanceBlastColor;
            ActionDefinition def;
            return actionId != null && defs.TryGetValue(actionId, out def) && def.Visuals != null && def.Visuals.IsSet ? def.Visuals.Color : new Color(0.9f, 0.9f, 0.9f);
        }

        /// <summary>
        /// Domes up around units (auras): a wireframe half-ellipsoid of the aura's radius and height over the unit, its
        /// latitude rings and slowly turning ribs fading in its last half second. A dome that slows actions (Chronosphere) also has a sweeping clock hand.
        /// </summary>
        /// <summary>
        /// Delayed explosions waiting to go off (an outer ring where it will hit, an inner one filling in toward the moment),
        /// and what channels link to: a beam (a line from the user to its target, flickering) or a tether (DrawTether).
        /// </summary>
        private void DrawBlastsAndBeams()
        {
            float now = Clock;
            foreach (var b in blasts.Values)
            {
                if (now < b.Start) continue;
                b.Move(now);
                float k = Mathf.Clamp01((now - b.Start) / Mathf.Max(0.01f, b.At - b.Start));
                AreaEdge(b.Center + Vector3.up * 0.05f, b.Radius, b.Color, 0.9f);
                markers.Circle(b.Center + Vector3.up * 0.05f, b.Radius * k, WithAlpha(Color.Lerp(b.Color, Color.white, k), 0.5f + 0.5f * k), 0.05f, 48);
            }
            foreach (var pair in beams)
            {
                var from = Director.FindView(pair.Key);
                var to = Director.FindView(pair.Value.Key);
                if (from == null || to == null) continue;
                Color c = DomeColor(pair.Value.Value);
                ActionDefinition def;
                if (!defs.TryGetValue(pair.Value.Value ?? "", out def) || !IsBeam(def)) { DrawTether(Chest(from), Chest(to), c, now); continue; }
                float flicker = 0.8f + 0.2f * Mathf.Sin(now * 40f);
                markers.Line(new[] { Chest(from), Chest(to) }, WithAlpha(c, 0.95f * flicker), WithAlpha(Color.white, 0.8f), 0.3f * flicker, 0.18f);
                if (Chance(30f)) Burst(sparks, Chest(to), 2, Color.Lerp(c, Color.white, 0.4f), 3f, 0.08f, 0.25f);
            }
        }

        private static bool IsBeam(ActionDefinition def) { return def.Visuals != null && def.Visuals.Kind == VfxKind.Beam; }

        private readonly Vector3[] tetherPoints = new Vector3[25];

        /// <summary>A channel's tether from its user to the unit it is linked to: two strands winding round each other, with
        /// pulses running along them to the target, on the battle's clock.</summary>
        private void DrawTether(Vector3 from, Vector3 to, Color c, float now)
        {
            Vector3 along = to - from;
            float length = along.magnitude;
            if (length < 0.05f) return;
            Vector3 side = Vector3.Cross(Vector3.up, along);
            side = side.sqrMagnitude < 1e-6f ? Vector3.right : side.normalized;
            Vector3 up = Vector3.Cross(along / length, side);
            int last = tetherPoints.Length - 1;
            float turns = Mathf.Max(1f, length * 0.35f);
            for (int strand = 0; strand < 2; strand++)
            {
                for (int i = 0; i <= last; i++)
                {
                    float k = i / (float)last, a = (k * turns - now * 0.9f + strand * 0.5f) * Mathf.PI * 2f;
                    float r = 0.12f * Mathf.Sin(k * Mathf.PI);   // the strands meet at both ends
                    tetherPoints[i] = from + along * k + side * (Mathf.Cos(a) * r) + up * (Mathf.Sin(a) * r);
                }
                markers.Line(tetherPoints, WithAlpha(c, 0.9f), WithAlpha(Color.Lerp(c, Color.white, 0.35f), 0.9f), 0.07f, 0.07f);
            }
            int pulses = Mathf.Max(1, Mathf.RoundToInt(length / 2.5f));
            for (int i = 0; i < pulses; i++)
            {
                float k = Mathf.Repeat(now * 3f / length + i / (float)pulses, 1f), half = Mathf.Min(0.04f, 0.15f / length);
                markers.Line(new[] { from + along * Mathf.Max(0f, k - half), from + along * Mathf.Min(1f, k + half) }, WithAlpha(c, 0.5f), Color.white, 0.1f, 0.16f);
            }
            if (Chance(12f)) Burst(sparks, to, 1, Color.Lerp(c, Color.white, 0.4f), 1.5f, 0.07f, 0.3f);
        }

        /// <summary>
        /// A random spawn at about 'perSecond' a second, on the battle's (scaled) clock: none while time is stopped (orders
        /// being given, a pause), when the particles already out are frozen too and would only pile up. For effects that
        /// keep emitting while something lasts (a beam, a wall's smoke, the Forsaken's change of form).
        /// </summary>
        private static bool Chance(float perSecond)
        {
            float dt = Time.deltaTime;
            return dt > 0f && Random.value < perSecond * dt;
        }

        /// <summary>
        /// NEUROSIS winding up: a storm of jagged darkness whirling up around the Forsaken, thicker toward the burst.
        /// REGRESSION winding up: darkness bleeding off the beast as it hunches (its view: ForsakenForm).
        /// </summary>
        private void DrawFormShifts()
        {
            float now = Clock;
            foreach (var w in windups)
            {
                if (w.Def == null || (w.Def.Id != "neurosis" && w.Def.Id != "regression" && w.Def.Id != "shattered_mind")) continue;
                var view = Director.FindView(w.ActorId);
                if (view == null || view.IsDead) continue;
                float p = Mathf.Clamp01((now - w.Start) / Mathf.Max(0.01f, w.Duration));
                Vector3 c = view.transform.position;
                bool shatter = w.Def.Id == "shattered_mind";
                bool neurosis = w.Def.Id == "neurosis" || shatter;   // SHATTERED MIND: NEUROSIS's storm, blood red
                float r = neurosis ? Mathf.Lerp(2.2f, 0.9f, p) : 1.2f;
                if (Chance(neurosis ? 36f + 24f * p : 21f))
                {
                    float a = Random.value * Mathf.PI * 2f;
                    Vector3 spot = c + new Vector3(Mathf.Cos(a) * r, Random.Range(0.2f, 2.2f), Mathf.Sin(a) * r);
                    Vector3 swirl = new Vector3(-Mathf.Sin(a), 0.6f, Mathf.Cos(a)) * (neurosis ? 4f : 1.5f);
                    if (Inked) VfxKit.Burst(shards, spot, neurosis ? 2 : 1, InkEdge, 1.5f, 0.2f, 0.4f, swirl);
                    Burst(puffs, spot, 1, shatter ? new Color(0.35f, 0.02f, 0.06f, 0.85f) : new Color(0.1f, 0.04f, 0.14f, 0.85f), 0.6f, 0.6f, 0.6f, swirl * 0.3f);
                }
                if (neurosis) markers.Circle(c + Vector3.up * 0.05f, r, WithAlpha(shatter ? new Color(0.85f, 0.15f, 0.25f) : new Color(0.45f, 0.15f, 0.55f), 0.3f + 0.5f * p), 0.06f, 7);
            }
        }

        private static readonly Color WallSmoke = new Color(0.55f, 0.55f, 0.62f, 0.55f), WallEdge = new Color(0.75f, 0.78f, 0.9f);

        /// <summary>
        /// Obstruction's walls: a thin, see-through sheet of smoke between two pillars. Faint strands sway across its face, its
        /// top and bottom edges are traced, the pillars stand solid at the ends, and smoke keeps curling off it.
        /// </summary>
        private void DrawWalls()
        {
            float now = Clock;
            foreach (var w in walls.Values)
            {
                float h = Mathf.Max(0.5f, w.Height);
                float fade = Mathf.Clamp01((w.EndsAt - now) / 0.4f);   // it thins out over its last moment
                Vector3 a = w.From, b = w.To;
                // The pillars.
                foreach (var p in new[] { a, b })
                {
                    markers.Line(new[] { p, p + Vector3.up * h }, WithAlpha(WallEdge, 0.9f * fade), WithAlpha(WallEdge, 0.6f * fade), 0.32f, 0.26f);
                    markers.Line(new[] { p + Vector3.up * h, p + Vector3.up * (h + 0.25f) }, WithAlpha(Color.white, 0.8f * fade), WithAlpha(Color.white, 0.2f * fade), 0.2f, 0.05f);
                }
                // The edges.
                markers.Line(new[] { a + Vector3.up * 0.05f, b + Vector3.up * 0.05f }, WithAlpha(WallEdge, 0.5f * fade), WithAlpha(WallEdge, 0.5f * fade), 0.06f, 0.06f);
                markers.Line(new[] { a + Vector3.up * h, b + Vector3.up * h }, WithAlpha(WallEdge, 0.35f * fade), WithAlpha(WallEdge, 0.35f * fade), 0.05f, 0.05f);
                // The smoky face: vertical strands, swaying and breathing.
                const int strands = 14;
                for (int i = 1; i < strands; i++)
                {
                    float t = i / (float)strands;
                    float sway = Mathf.Sin(now * 1.7f + i * 1.3f) * 0.18f;
                    Vector3 foot = Vector3.Lerp(a, b, t), top = Vector3.Lerp(a, b, Mathf.Clamp01(t + sway / Mathf.Max(1f, (b - a).magnitude)));
                    float breathe = 0.5f + 0.5f * Mathf.Sin(now * 2.3f + i * 0.7f);
                    markers.Line(new[] { foot, top + Vector3.up * h * 0.95f }, WithAlpha(WallSmoke, (0.22f + 0.18f * breathe) * fade), WithAlpha(WallSmoke, 0.05f * fade), 0.55f, 0.35f);
                }
                if (Chance(21f * fade))
                    Burst(puffs, Vector3.Lerp(a, b, Random.value) + Vector3.up * Random.Range(0.2f, h), 1, WithAlpha(WallSmoke, 0.4f), 0.4f, 0.8f, 1.2f, Vector3.up * 0.4f);
            }
        }

        private void DrawDomes()
        {
            float now = Clock;
            foreach (var d in domes.Values)
            {
                var view = Director.FindView(d.ActorId);
                if ((view == null && !d.Anchored) || now < d.Start) continue;
                float fade = Mathf.Clamp01((d.EndsAt - now) / 0.5f) * Mathf.Clamp01((now - d.Start) / 0.15f);
                if (fade <= 0f) continue;
                Color c = DomeColor(d.ActionId);
                Vector3 feet = d.Anchored ? d.Center : view.transform.position;
                float h = d.Height > 0f ? d.Height : (d.Anchored ? 0.6f : 2f);   // a zone is a low cap on the ground
                float pulse = 0.85f + 0.15f * Mathf.Sin(now * 6f);
                AreaEdge(feet, d.Radius, c, 0.85f * fade * pulse);   // where it ends on the ground
                for (int i = 1; i < 4; i++)
                {
                    float k = i / 4f;   // up toward the top
                    markers.Circle(feet + Vector3.up * (h * k), d.Radius * Mathf.Sqrt(1f - k * k), WithAlpha(c, 0.4f * fade * pulse), 0.035f, 56);
                }
                const int ribs = 8;
                float spin = now * (d.SlowsTime ? -0.6f : 0.4f);
                for (int r = 0; r < ribs; r++)
                {
                    float a = spin + r * Mathf.PI * 2f / ribs;
                    Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    var pts = new Vector3[7];
                    for (int j = 0; j < pts.Length; j++)
                    {
                        float t = j / (float)(pts.Length - 1) * Mathf.PI * 0.5f;
                        pts[j] = feet + dir * (d.Radius * Mathf.Cos(t)) + Vector3.up * (h * Mathf.Sin(t));
                    }
                    markers.Polyline(pts, WithAlpha(c, 0.3f * fade), 0.03f);
                }
                if (d.SlowsTime)
                {
                    float a = -now * 2.5f;
                    markers.Line(new[] { feet + Vector3.up * 0.05f, feet + Vector3.up * 0.05f + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * d.Radius }, WithAlpha(c, 0.7f * fade), WithAlpha(c, 0.1f), 0.08f, 0.03f);
                }
            }
        }

        /// <summary>Charging: two purple rings at the feet that widen toward full power, pulsing faster once it is full.</summary>
        private void DrawCharges()
        {
            float now = Clock;
            foreach (var c in charges.Values)
            {
                var view = Director.FindView(c.ActorId);
                if (view == null) continue;
                float p = Mathf.Clamp01((now - c.Start) / c.Duration);
                float pulse = 0.6f + 0.4f * Mathf.Sin(now * (p >= 1f ? 18f : 7f));
                var color = new Color(0.8f, 0.45f, 1f, 0.5f + 0.4f * pulse);
                markers.Circle(view.transform.position, Mathf.Lerp(0.35f, 1.4f, p), color, 0.05f + 0.06f * p, 40);
                markers.Circle(view.transform.position, Mathf.Lerp(0.35f, 1.4f, p) * (0.55f + 0.1f * pulse), WithAlpha(color, 0.4f), 0.04f, 32);
            }
        }

        /// <summary>A channel that ends in a hit is marked like a windup toward it: the rings, the aim, the area it will cover.
        /// (One whose hit is a blast of its own, Seek's, shows that instead.)</summary>
        private void ShowChannelWindup(TimelineEvent evt, ChannelInfo ch)
        {
            ActionDefinition def;
            if (!defs.TryGetValue(ch.ActionId ?? "", out def) || !(ch.LandsAfter || ((def.ShowsHeavyChannel || (ch.Heavy && def.ChannelEndsInHit)) && def.Shape == AreaShape.None))) return;
            Vector3 aim; Vector2 reach;
            lastAim.TryGetValue(evt.ActorId, out aim);
            lastReach.TryGetValue(evt.ActorId, out reach);
            windups.RemoveAll(x => x.ActorId == evt.ActorId && x.Def.Id == def.Id);
            windups.Add(new Windup { MadeHeavy = ch.Heavy, Def = def, ActorId = evt.ActorId, TargetId = evt.TargetId, TargetPos = aim, Start = evt.SimTime, Duration = ch.Seconds, Range = reach.x, Radius = reach.y });
        }

        private void DrawWindups()
        {
            float now = Clock;
            foreach (var w in windups)
            {
                var actor = Director.FindView(w.ActorId);
                if (actor == null) continue;
                float p = Mathf.Clamp01((now - w.Start) / Mathf.Max(0.01f, w.Duration));
                var def = w.Def;
                var s = StyleFor(def);
                Color c = w.Heavy ? HeavyColor : LightColor;

                // Charge ring at the feet fills up to the moment it fires; heavy windups read orange. Inked: a rune circle
                // that opens and turns faster as it charges, trembling bright at the end.
                if (Inked)
                {
                    bool heavyWindup = w.Heavy;
                    float spin = (heavyWindup ? -1f : 1f) * (40f + 260f * p * p) * (now - w.Start);
                    kit.Decal(VfxKit.Tex.Sigil, VfxKit.Mode.Glow, actor.transform.position, Mathf.Lerp(1.5f, 2.6f, p), spin, WithAlpha(c, 0.35f + 0.6f * p));
                    if (p > 0.7f) kit.Decal(VfxKit.Tex.Ring, VfxKit.Mode.Glow, actor.transform.position, Mathf.Lerp(3.4f, 2.8f, (p - 0.7f) / 0.3f), -spin, WithAlpha(c, (p - 0.7f) * 3f));
                }
                else markers.Circle(actor.transform.position, Mathf.Lerp(0.15f, 0.95f, p), WithAlpha(c, 0.35f + 0.6f * p), 0.03f + 0.05f * p, 32);

                var target = Director.FindView(w.TargetId);
                if (target != null && target != actor && def.IsRanged)
                {
                    bool laser = s.Kind == VfxKind.Tracer && s.Width >= 0.09f;   // snipe / tracking shot: a laser sight
                    Color aim = laser ? WithAlpha(s.Color, 0.25f + 0.6f * p) : WithAlpha(s.Color, 0.1f + 0.3f * p);
                    Vector3 at = w.Locked ? w.LockedAt : Chest(target);   // a hitscan shot stops tracking just before it fires
                    if (w.Locked) aim = WithAlpha(Color.Lerp(s.Color, Color.white, 0.5f), 0.9f);
                    markers.Line(new[] { Chest(actor) + Vector3.up * 0.2f, at }, aim, aim, laser || w.Locked ? 0.035f : 0.015f, laser || w.Locked ? 0.02f : 0.01f);
                    if (laser) markers.Circle(new Vector3(at.x, target.transform.position.y, at.z), Mathf.Lerp(1.2f, 0.5f, p), aim, 0.05f, 24);   // closing reticle
                }

                // Ground telegraphs for area attacks: the outline, and a fill that grows to the edge as it charges.
                float range = RangeOr(w.Range, def), radius = RadiusOr(w.Radius, def);
                if (def.Shape == AreaShape.Circle && radius > 0f)
                {
                    Vector3 center = ActionBehaviors.Get(def.BehaviorId).AreaAroundUser(def) ? actor.transform.position : w.TargetPos;
                    if (Inked)
                    {
                        // The area: a soft painted band inside the edge, the edge itself crisp (AreaEdge), and a sigil
                        // filling it out to the edge as it charges.
                        kit.Decal(VfxKit.Tex.Ring, VfxKit.Mode.Paint, center, radius * 2f / 0.86f, now * 8f, WithAlpha(s.Color, 0.4f));
                        kit.Decal(VfxKit.Tex.Sigil, VfxKit.Mode.Glow, center, Mathf.Max(0.1f, radius * p) * 2f / 0.95f, -now * 25f, WithAlpha(s.Color, 0.25f + 0.35f * p));
                    }
                    else markers.Circle(center, radius * p, WithAlpha(s.Color, 0.4f), 0.04f, 48);
                    AreaEdge(center, radius, s.Color, 0.95f);
                }
                else if (def.Shape == AreaShape.Cone && radius > 0f)
                {
                    // A cone (Repress): its edge, and an arc sweeping out to the edge as it winds up.
                    Vector3 from = actor.transform.position + Vector3.up * 0.05f;
                    Vector3 dir = Flat(w.TargetPos - from);
                    if (dir.sqrMagnitude < 1e-4f) dir = actor.transform.forward;
                    var edge = WorldMarkers.ConeOutline(from, dir, radius, def.ConeAngle);
                    var loop = new Vector3[edge.Length + 1]; System.Array.Copy(edge, loop, edge.Length); loop[edge.Length] = edge[0];
                    markers.Polyline(loop, WithAlpha(s.Color, 0.9f), 0.07f);
                    var grow = WorldMarkers.ConeOutline(from, dir, Mathf.Max(0.1f, radius * p), def.ConeAngle);
                    var arc = new Vector3[grow.Length - 1]; System.Array.Copy(grow, 1, arc, 0, arc.Length);
                    markers.Polyline(arc, WithAlpha(s.Color, 0.45f), 0.05f);
                }
                else if (def.Shape == AreaShape.Line)
                {
                    Vector3 from = actor.transform.position;
                    Vector3 dir = Flat(w.TargetPos - from);
                    if (dir.sqrMagnitude < 1e-4f) dir = actor.transform.forward;
                    dir.Normalize();
                    Vector3 side = Vector3.Cross(Vector3.up, dir) * (def.LineWidth / 2f);
                    float aimDist = Mathf.Min(Flat(w.TargetPos - from).magnitude, range);
                    Vector3 bend = LinePoint(def, from, w.TargetPos, dir, aimDist), end = LinePoint(def, from, w.TargetPos, dir, range);
                    markers.Polyline(new[] { from - side, bend - side, end - side, end + side, bend + side, from + side, from - side }, WithAlpha(s.Color, 0.7f), 0.05f);
                    float fill = range * p;
                    markers.Line(fill <= aimDist ? new[] { from, LinePoint(def, from, w.TargetPos, dir, fill) } : new[] { from, bend, LinePoint(def, from, w.TargetPos, dir, fill) },
                        WithAlpha(s.Color, 0.45f), WithAlpha(s.Color, 0.45f), def.LineWidth * 0.8f, def.LineWidth * 0.8f);
                }
                else if (def.BehaviorId == "charge")
                {
                    // Charge: the lane it will rush down (the full run, about a body wide), filling as it winds up.
                    Vector3 from = actor.transform.position;
                    Vector3 dir = Flat(w.TargetPos - from);
                    if (dir.sqrMagnitude < 1e-4f) dir = actor.transform.forward;
                    dir.Normalize();
                    Vector3 side = Vector3.Cross(Vector3.up, dir) * 0.6f, end = from + dir * range;
                    markers.Polyline(new[] { from - side, end - side, end + side, from + side, from - side }, WithAlpha(s.Color, 0.7f), 0.05f);
                    markers.Line(new[] { from, from + dir * (range * p) }, WithAlpha(s.Color, 0.45f), WithAlpha(s.Color, 0.45f), 1f, 1f);
                }
                else if (def.BehaviorId == "trap" && radius > 0f)
                {
                    AreaEdge(w.TargetPos, radius, s.Color, 0.35f + 0.5f * p);
                }
            }
        }

        /// <summary>
        /// Where an area ends, readable at any size: a crisp line exactly on its edge, and a fainter one just inside it, so
        /// the edge reads as a boundary rather than a soft band (a big area's painted ring blurs wide: Mental Overload, Tear
        /// Apart Reality). Round at any radius (WorldMarkers.Circle adds segments as it grows).
        /// </summary>
        private void AreaEdge(Vector3 center, float radius, Color color, float alpha = 1f)
        {
            if (radius <= 0f) return;
            markers.Circle(center, radius, WithAlpha(Color.Lerp(color, Color.white, 0.25f), alpha), 0.09f, 64);
            if (radius > 1.2f) markers.Circle(center, radius - 0.25f, WithAlpha(color, 0.3f * alpha), 0.05f, 64);
        }

        /// <summary>
        /// Hovering a unit shows what it is aiming at: a line and ring to its target (or the area it will hit). A unit
        /// chasing somebody shows that target too. It also shows everything
        /// aimed at it: each unit winding up on it, chasing it or holding a queued order on it (an area it stands in included)
        /// is highlighted, with a line to the hovered unit, both pulsing.
        /// </summary>
        private void DrawHover()
        {
            HoverThreats.Clear();
            var view = HoverOverride != null ? Director.FindView(HoverOverride) : UnitUnderMouse();
            HoveredUnitId = view != null ? view.UnitId : null;
            if (view == null) return;
            DrawIncoming(view);
            var w = windups.Find(x => x.ActorId == view.UnitId);
            KeyValuePair<string, QueuedActionInfo> order;
            bool hasOrder = orders.TryGetValue(view.UnitId, out order);
            if (w == null && !hasOrder) return;

            Vector3 from = Chest(view);
            if (w != null)
            {
                Color c = w.Heavy ? HeavyColor : WithAlpha(StyleFor(w.Def).Color, 1f);
                var target = Director.FindView(w.TargetId);
                if (target != null && target != view)
                {
                    markers.Line(new[] { from, w.Locked ? w.LockedAt : Chest(target) }, c, c, 0.07f, 0.07f);
                    markers.Circle(target.transform.position, 0.95f, c, 0.09f, 40);
                    UnitHighlighter.Request(target, c);   // outlined even behind cover
                }
                else if (w.Def.Targeting == TargetType.Position)
                {
                    markers.Line(new[] { from, w.TargetPos + Vector3.up * 0.2f }, c, c, 0.05f, 0.05f);
                    float wr = RadiusOr(w.Radius, w.Def);
                    markers.Circle(w.TargetPos, wr > 0f ? wr : 0.6f, c, 0.08f, 48);
                }
            }
            else
            {
                var ordered = Director.FindView(order.Key);
                if (ordered == null) return;
                Color oc = OrderColor;
                markers.Line(new[] { from, Chest(ordered) }, oc, WithAlpha(oc, 0.4f), 0.05f, 0.03f);
                markers.Circle(ordered.transform.position, 0.95f, oc, 0.06f, 40);
                UnitHighlighter.Request(ordered, oc);
            }
        }

        private static readonly Color OrderColor = new Color(1f, 0.85f, 0.4f);

        /// <summary>
        /// Everything aimed at 'view' (see DrawHover): pulsing lines from each attacker, rings and highlights on them. What is
        /// winding up on it is listed in HoverThreats.
        /// </summary>
        private void DrawIncoming(UnitView view)
        {
            float pulse = UnitHighlighter.Pulse;
            float width = Mathf.Lerp(0.04f, 0.12f, pulse);
            Vector3 to = Chest(view);
            foreach (var w in windups)
            {
                if (w.ActorId == view.UnitId || !Threatens(w, view)) continue;
                var attacker = Director.FindView(w.ActorId);
                if (attacker == null) continue;
                Color c = w.Heavy ? HeavyColor : WithAlpha(StyleFor(w.Def).Color, 1f);
                Color line = WithAlpha(c, Mathf.Lerp(0.45f, 1f, pulse));
                markers.Line(new[] { Chest(attacker), to }, line, line, width, width);
                markers.Circle(attacker.transform.position, Mathf.Lerp(0.8f, 1.05f, pulse), line, 0.07f, 40);
                UnitHighlighter.Request(attacker, c, true);
                HoverThreats.Add(new Threat { Attacker = NameOf(w.ActorId), Ability = w.Def.DisplayName, Left = Mathf.Max(0f, w.Start + w.Duration - Clock) });
            }
            foreach (var pair in orders)
            {
                if (pair.Value.Key != view.UnitId || pair.Key == view.UnitId || windups.Exists(x => x.ActorId == pair.Key)) continue;
                var attacker = Director.FindView(pair.Key);
                if (attacker == null) continue;
                Color line = WithAlpha(OrderColor, Mathf.Lerp(0.35f, 0.9f, pulse));
                markers.Line(new[] { Chest(attacker), to }, line, line, width * 0.7f, width * 0.7f);
                UnitHighlighter.Request(attacker, OrderColor, true);
            }
        }

        /// <summary>Whether this windup will hit 'view': aimed at it, or an enemy-hitting area that covers where it stands.</summary>
        private bool Threatens(Windup w, UnitView view)
        {
            if (w.TargetId == view.UnitId) return true;
            var def = w.Def;
            if (def.Shape == AreaShape.None || TeamOf(w.ActorId) == TeamOf(view.UnitId)) return false;
            var actor = Director.FindView(w.ActorId);
            if (actor == null) return false;
            Vector3 p = Flat(view.transform.position);
            const float body = 0.4f;
            if (def.Shape == AreaShape.Circle)
            {
                Vector3 center = Flat(ActionBehaviors.Get(def.BehaviorId).AreaAroundUser(def) ? actor.transform.position : w.TargetPos);
                return Vector3.Distance(p, center) <= RadiusOr(w.Radius, def) + body;
            }
            Vector3 origin = Flat(actor.transform.position), dir = Flat(w.TargetPos) - origin;
            if (dir.sqrMagnitude < 1e-4f) return false;
            dir.Normalize();
            Vector3 v = p - origin;
            float along = Vector3.Dot(v, dir);
            return along >= -body && along <= RangeOr(w.Range, def) + body && (v - dir * along).magnitude <= def.LineWidth / 2f + body;
        }

        /// <summary>The range the sim gave (its user's, Etchings and all), or, with none recorded, the ability's own.</summary>
        private static float RangeOr(float recorded, ActionDefinition def) { return recorded > 0f ? recorded : def.Range; }
        private static float RadiusOr(float recorded, ActionDefinition def) { return recorded > 0f ? recorded : def.AreaRadius; }

        private readonly Dictionary<string, Team> teamNow = new Dictionary<string, Team>();   // sides changed since the battle began (TeamChanged: INSANITY)

        private Team? TeamOf(string unitId)
        {
            if (unitId == null || Director == null || Director.Timeline == null || Director.Timeline.InitialState == null) return null;
            Team now;
            if (teamNow.TryGetValue(unitId, out now)) return now;
            var u = Director.Timeline.InitialState.Units.Find(x => x.Id == unitId);
            if (u == null) summoned.TryGetValue(unitId, out u);
            return u != null ? u.Team : (Team?)null;
        }

        private UnitView UnitUnderMouse()
        {
            var cam = Cam;
            if (cam == null || Director == null) return null;
            Physics.SyncTransforms();   // views move by script; colliders must follow (physics may be frozen)
            var hits = Physics.RaycastAll(cam.ScreenPointToRay(GameInput.PointerPosition), 500f);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                var v = h.collider.GetComponentInParent<UnitView>();
                if (v != null) return v;
            }
            return null;
        }

        private string NameOf(string unitId)
        {
            if (unitId == null || Director == null || Director.Timeline == null) return "?";
            var u = Director.Timeline.InitialState.Units.Find(x => x.Id == unitId);
            if (u == null) summoned.TryGetValue(unitId, out u);
            return u != null ? u.DisplayName : "?";
        }

        private void DrawStatuses()
        {
            float now = Clock;
            foreach (var kv in statuses)
            {
                var view = Director.FindView(kv.Key);
                if (view == null) continue;
                Vector3 feet = view.transform.position;
                float r = 0.75f;
                foreach (var id in kv.Value)
                {
                    StatusDisplay.Look look;
                    if (!StatusDisplay.TryGet(id, out look) || look.Word == null) continue;
                    if (id == StatusIds.Blocking || (id == StatusIds.Guarded && HoldsShield(kv.Key))) continue;   // its shield or prism shows it (DrawGuards)
                    if (id == StatusIds.Perplexity) { DrawPerplexity(view, now); continue; }
                    if (id == StatusIds.Nemesis) { DrawNemesisSigil(view, look.Color, now); continue; }
                    if (id == StatusIds.Marked)
                    {
                        // Spinning diamond over the head.
                        Vector3 top = Head(view) + Vector3.up * 0.45f;
                        float a = now * 3f;
                        var pts = new Vector3[5];
                        for (int i = 0; i < 5; i++)
                        {
                            float ang = a + i * Mathf.PI / 2f;
                            pts[i] = top + new Vector3(Mathf.Cos(ang) * 0.22f, (i % 2 == 0 ? 0.18f : -0.18f), Mathf.Sin(ang) * 0.22f);
                        }
                        markers.Line(pts, look.Color, look.Color, 0.04f, 0.04f);
                        continue;
                    }
                    float pulse = 0.75f + 0.25f * Mathf.Sin(now * 5f + r * 7f);
                    int segments = id == StatusIds.Guarded ? 6 : id == StatusIds.Immobilized ? 8 : 36;   // shield hexagon, chain octagon
                    if (Inked && segments > 8) kit.Decal(VfxKit.Tex.Ring, VfxKit.Mode.Paint, feet, r * 2f / 0.86f, now * (r > 0.8f ? -25f : 25f) + r * 90f, WithAlpha(look.Color, 0.8f * pulse));
                    else markers.Circle(feet, r, WithAlpha(look.Color, 0.8f * pulse), 0.05f, segments);
                    r += 0.15f;
                }
                if (Inked) DrawStatusIcons(view, kv.Value, now);
            }

            // Stun stars orbiting the head.
            foreach (var id in stunned)
            {
                var view = Director.FindView(id);
                if (view == null) continue;
                Vector3 c = Head(view) + Vector3.up * 0.3f;
                for (int i = 0; i < 3; i++)
                {
                    float a = now * 4f + i * Mathf.PI * 2f / 3f;
                    markers.Circle(c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.35f, 0.07f, new Color(1f, 0.9f, 0.3f), 0.07f, 6);
                }
            }
        }

        /// <summary>Karranos Sigil's mark over a NEMESIS's head: a ring around an inverted triangle cut by a blade, turning
        /// slowly and facing the camera.</summary>
        private void DrawNemesisSigil(UnitView view, Color color, float now)
        {
            Vector3 c = Head(view) + Vector3.up * 0.55f;
            var cam = Camera.main;
            Vector3 right = cam != null ? cam.transform.right : Vector3.right, up = cam != null ? cam.transform.up : Vector3.up;
            float pulse = 0.85f + 0.15f * Mathf.Sin(now * 4f);
            float r = 0.3f * pulse, spin = now * 0.8f;
            System.Func<float, float, Vector3> at = (ang, rad) => c + (right * Mathf.Cos(ang) + up * Mathf.Sin(ang)) * rad;
            var ring = new Vector3[25];
            for (int i = 0; i < ring.Length; i++) ring[i] = at(i * Mathf.PI * 2f / 24f, r);
            markers.Line(ring, color, color, 0.035f, 0.035f);
            var tri = new Vector3[4];
            for (int i = 0; i < 4; i++) tri[i] = at(spin - Mathf.PI / 2f + i * Mathf.PI * 2f / 3f, r * 0.82f);   // point down
            markers.Line(tri, color, color, 0.03f, 0.03f);
            markers.Line(new[] { c + up * r * 1.25f, c - up * r * 1.25f }, color, color, 0.03f, 0.03f);   // the blade through it
        }

        /// <summary>Hit flash (white) and hidden (darkened) as color overrides on the unit's renderers.</summary>
        private void UpdateTints(float dt)
        {
            if (Director == null || Director.Timeline == null) return;
            var keys = new List<UnitView>(flashes.Keys);
            foreach (var v in keys) flashes[v] -= dt;

            foreach (var u in Director.Timeline.InitialState.Units)
            {
                var view = Director.FindView(u.Id);
                if (view == null) continue;
                float flash;
                bool flashing = flashes.TryGetValue(view, out flash) && flash > 0f;
                HashSet<string> set;
                bool hidden = statuses.TryGetValue(u.Id, out set) && set.Contains(StatusIds.Hidden);
                // Melded (Stitch): gone inside its target, so not drawn at all until it comes out.
                bool melded = set != null && (set.Contains(StatusIds.Melded) || set.Contains(StatusIds.Voided));   // VOIDED: out of the world altogether
                if (melded != meldHidden.Contains(view))
                {
                    foreach (var r in Renderers(view)) if (r != null) r.enabled = !melded;
                    if (melded) meldHidden.Add(view); else meldHidden.Remove(view);
                }
                if (!flashing && !hidden)
                {
                    if (tinted.Remove(view)) foreach (var r in Renderers(view)) if (r != null) r.SetPropertyBlock(null);
                    continue;
                }
                foreach (var r in Renderers(view))
                {
                    if (r == null || r.sharedMaterial == null) continue;
                    var m = r.sharedMaterial;
                    Color baseColor = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
                    Color c = hidden ? Color.Lerp(baseColor, new Color(0.15f, 0.18f, 0.25f), 0.65f) : baseColor;
                    if (flashing) c = Color.Lerp(c, Color.white, 0.85f);
                    r.GetPropertyBlock(block);
                    block.SetColor("_BaseColor", c);
                    block.SetColor("_Color", c);
                    r.SetPropertyBlock(block);
                }
                tinted.Add(view);
            }
        }

        private readonly HashSet<UnitView> meldHidden = new HashSet<UnitView>();

        private Renderer[] Renderers(UnitView view)
        {
            Renderer[] rs;
            if (!renderers.TryGetValue(view, out rs))
                renderers[view] = rs = System.Array.FindAll(view.GetComponentsInChildren<Renderer>(), r => r.name != "HighlightShell");   // not UnitHighlighter's shells
            return rs;
        }

        private GUIStyle bulletStyle;

        /// <summary>"BULLET" over each unit a redirectable bullet is in.</summary>
        private void DrawBulletLabels(Camera cam)
        {
            if (bullets.Count == 0) return;
            if (bulletStyle == null) { bulletStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = 13 }; }
            foreach (var kv in bullets)
            {
                var view = Director != null ? Director.FindView(kv.Value) : null;
                Vector2 sp;
                if (view == null || !UiScale.WorldToGui(cam, Head(view) + Vector3.up * 1.35f, out sp)) continue;
                OutlinedLabel(new Rect(sp.x - 60f, sp.y - 10f, 120f, 20f), GameText.Get("float.bullet", "BULLET"), bulletStyle, BulletColor, 1f);
            }
        }

        private void OnGUI()
        {
            if (UiModal.Open) return;   // a UI Toolkit screen (Controls...) is up over the battle
            var cam = Cam;
            if (cam == null) return;
            GUI.depth = 3;   // over the HUD's bars, under the orders panel and its ability popup
            UiScale.Begin();
            if (TacticalView.On) DrawProjectileEtas(cam);   // the tactical view's one label: each projectile's time to impact
            if (UiDeclutter.On) return;   // Alt: no labels or combat text
            DrawBulletLabels(cam);
            if (texts.Count == 0) return;
            if (textStyle == null) textStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Overflow };

            foreach (var t in texts)
            {
                float k = t.Age / t.Life;
                Vector3 world = t.Pos + Vector3.up * (0.9f * k);
                Vector2 sp;
                if (!UiScale.WorldToGui(cam, world, out sp)) continue;
                float pop = k < 0.12f ? Mathf.Lerp(1.5f, 1f, k / 0.12f) : 1f;
                textStyle.fontSize = Mathf.RoundToInt(t.Size * TextScale * pop);
                float alpha = k < 0.7f ? 1f : 1f - (k - 0.7f) / 0.3f;
                // As wide and tall as the text at its current size (it pops in bigger), so a long word never clips.
                Vector2 size = textStyle.CalcSize(new GUIContent(t.Text));
                float w = Mathf.Max(200f, size.x + 16f), h = Mathf.Max(40f, size.y + 8f);
                var rect = new Rect(sp.x - w / 2f, sp.y - h / 2f, w, h);
                OutlinedLabel(rect, t.Text, textStyle, WithAlpha(t.Color, alpha), Mathf.Max(1f, textStyle.fontSize / 12f) * t.Weight);
            }
        }

        // ------------------------------------------------------------------ helpers

        private static readonly Vector2[] OutlineDirs =
        {
            new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, 1), new Vector2(0, -1),
            new Vector2(0.71f, 0.71f), new Vector2(-0.71f, 0.71f), new Vector2(0.71f, -0.71f), new Vector2(-0.71f, -0.71f),
        };

        /// <summary>Text with a dark outline all round (eight offset copies underneath), so it reads over anything.</summary>
        public static void OutlinedLabel(Rect rect, string text, GUIStyle style, Color color, float thickness = 1.5f)
        {
            var old = style.normal.textColor;
            style.normal.textColor = new Color(0f, 0f, 0f, 0.9f * color.a);
            foreach (var d in OutlineDirs) GUI.Label(new Rect(rect.x + d.x * thickness, rect.y + d.y * thickness, rect.width, rect.height), text, style);
            style.normal.textColor = color;
            GUI.Label(rect, text, style);
            style.normal.textColor = old;
        }

        private float HeightOf(UnitView v)
        {
            float h;
            return heights.TryGetValue(v.UnitId ?? "", out h) ? h : 1.8f;
        }

        private Vector3 Chest(UnitView v) { return v.transform.position + Vector3.up * (HeightOf(v) * 0.6f); }
        private Vector3 Head(UnitView v) { return v.transform.position + Vector3.up * (HeightOf(v) + 0.2f); }
        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>A point 'along' metres down a Line attack aimed at targetPos, at the line's height there.</summary>
        private static Vector3 LinePoint(ActionDefinition def, Vector3 from, Vector3 targetPos, Vector3 dir, float along)
        {
            Vector3 p = from + dir * along;
            p.y = def.IsRanged ? BattleSimulation.LineHeightAt(from, targetPos, along) : from.y;   // melee sweeps stay level
            return p;
        }
        private static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        /// <summary>A line drawn with a VfxKit stroke (brushy grain; Glow adds light, Paint lays colour, Ink erodes).</summary>
        private void AddStroke(Vector3[] points, Color color, float width, float life, float endWidth, VfxKit.Mode mode, bool sweep = false)
        {
            if (!Inked) { AddLine(points, color, width, life, endWidth, sweep); return; }
            lines.Add(Trailing(new LineFx { Points = points, Color = color, Width = width, EndWidth = endWidth < 0f ? width : endWidth, Life = life, Sweep = sweep, Mode = (int)mode }));
        }

        private void AddLine(Vector3[] points, Color color, float width, float life, float endWidth = -1f, bool sweep = false)
        {
            lines.Add(Trailing(new LineFx { Points = points, Color = color, Width = width, EndWidth = endWidth < 0f ? width : endWidth, Life = life, Sweep = sweep }));
        }

        // A trail being laid (BeginTrail..EndTrail): lines added meanwhile grow from their start behind 'trailOf' as it travels.
        private Transform trailOf;
        private Vector3 trailTo;
        private float trailUntil;

        /// <summary>Lines added until EndTrail grow behind 'actor' as it travels to 'to' over 'seconds', instead of being drawn
        /// whole at once: each one's far end (where it ends at 'to') rides on the unit until it gets there.</summary>
        private void BeginTrail(UnitView actor, Vector3 to, float seconds)
        {
            trailOf = actor != null && seconds > 0.01f ? actor.transform : null;
            trailTo = to;
            trailUntil = Clock + seconds;
        }

        private void EndTrail() { trailOf = null; }

        private LineFx Trailing(LineFx l)
        {
            if (trailOf == null || l.Points == null || l.Points.Length < 2) return l;
            l.Points = (Vector3[])l.Points.Clone();
            int last = l.Points.Length - 1;
            l.FollowEnd = l.Points[last];
            l.FollowOffset = l.FollowEnd - trailTo;
            l.Follow = trailOf;
            l.FollowUntil = trailUntil;
            l.Points[last] = l.Points[0];
            return l;
        }

        private static readonly Color DodgeColor = new Color(0.4f, 1f, 0.95f);
        private string dodgeToldFor;

        /// <summary>The dodge 'unitId' is about to make is told by TellDodge, not as it happens.</summary>
        public void DodgeToldBy(string unitId) { dodgeToldFor = unitId; }

        /// <summary>"Dodge!" over 'unitId' now.</summary>
        public void TellDodge(string unitId)
        {
            dodgeToldFor = null;
            var view = Director != null ? Director.FindView(unitId) : null;
            if (view != null) AddText(Head(view), GameText.Get("float.dodge_told", "Dodge!"), DodgeColor, 24f, 1.2f);
        }

        private void AddText(Vector3 pos, string text, Color color, float size, float weight = 1f)
        {
            // Small jitter so simultaneous numbers on one unit don't stack exactly.
            pos += new Vector3(Random.Range(-0.25f, 0.25f), Random.Range(0f, 0.2f), Random.Range(-0.25f, 0.25f));
            texts.Add(new TextFx { Pos = pos, Text = text, Color = color, Size = size, Life = TextSeconds, Weight = weight });
        }

        private static Vector3[] Zigzag(Vector3 a, Vector3 b, int segments, float amplitude)
        {
            var pts = new Vector3[segments + 1];
            Vector3 side = Vector3.Cross(Vector3.up, (b - a).normalized);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float off = (i == 0 || i == segments) ? 0f : Random.Range(-amplitude, amplitude);
                pts[i] = Vector3.Lerp(a, b, t) + side * off + Vector3.up * (off * 0.5f);
            }
            return pts;
        }

        /// <summary>The guard breaks (Block goes down): its hexagon shatters outward in the guard's blue, shards fly and fall,
        /// and an orange crack ring follows, with a flash on the unit.</summary>
        private void GuardShatter(UnitView target)
        {
            var guardBlue = new Color(0.55f, 0.85f, 1f);
            var crack = new Color(1f, 0.5f, 0.2f);
            Vector3 at = target.transform.position;
            rings.Add(new RingFx { Center = at, From = 0.5f, To = 2.4f, Width = 0.14f, Life = 0.35f, Color = guardBlue, Segments = 6 });
            rings.Add(new RingFx { Center = at, From = 0.3f, To = 1.6f, Width = 0.08f, Life = 0.5f, Color = crack, Segments = 6 });
            Burst(sparks, Chest(target), 34, guardBlue, 6f, 0.15f, 0.55f, Vector3.down * 0.4f);   // the shards
            Burst(sparks, Chest(target), 12, crack, 3.5f, 0.1f, 0.4f);
            flashes[target] = 0.2f;
        }

        private static void Burst(ParticleSystem ps, Vector3 pos, int count, Color color, float speed, float size, float life, Vector3 bias = default(Vector3))
        {
            var p = new ParticleSystem.EmitParams();
            for (int i = 0; i < count; i++)
            {
                p.position = pos;
                p.velocity = (Random.onUnitSphere + bias) * speed * Random.Range(0.4f, 1f);
                p.startColor = color;
                p.startSize = size * Random.Range(0.6f, 1.3f);
                p.startLifetime = life * Random.Range(0.6f, 1.3f);
                ps.Emit(p, 1);
            }
        }
    }
}
