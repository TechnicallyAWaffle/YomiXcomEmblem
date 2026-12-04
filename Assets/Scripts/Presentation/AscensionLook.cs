using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// How a unit under BROKEN ASCENSION looks (the status BrokenAscensionBehavior.StatusId, from the timeline's StatusApplied,
    /// StatusExpired and Death events): it grows to Grow times its size over GrowSeconds, and a golden aura of crackling
    /// energy (short, bright, jittering sparks and streaks) plays around it. Both go when the status does, or the unit dies.
    /// CombatVfx adds it to itself.
    /// </summary>
    public class AscensionLook : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Director = s.Director;
        }

        public PlaybackDirector Director;
        [Tooltip("How much larger an ascended unit is.")]
        public float Grow = 1.3f;
        public float GrowSeconds = 0.6f;
        public Color Gold = new Color(1f, 0.82f, 0.3f, 1f);

        private class Ascended { public float Since; public Vector3 BaseScale; public bool HasBase; public ParticleSystem Aura; }

        private readonly Dictionary<string, Ascended> ascended = new Dictionary<string, Ascended>();
        private int scanned;
        private float lastClock;
        private Material material;

        private void Update()
        {
            var timeline = Director != null ? Director.Timeline : null;
            if (timeline == null) { Clear(); return; }
            float clock = Director.PlaybackClock;
            if (clock < lastClock - 1e-4f || scanned > timeline.Events.Count) Clear();   // scrubbed back or a new battle: read again
            lastClock = clock;
            for (; scanned < timeline.Events.Count; scanned++)
            {
                var e = timeline.Events[scanned];
                if (e.SimTime > clock + 1e-4f) break;
                if (e.Type == TacticsGame.Core.EventType.StatusApplied && e.TargetId != null && (e.Payload as string) == BrokenAscensionBehavior.StatusId)
                {
                    if (!ascended.ContainsKey(e.TargetId)) ascended[e.TargetId] = new Ascended { Since = e.SimTime };
                }
                else if (e.Type == TacticsGame.Core.EventType.StatusExpired && e.ActorId != null && (e.Payload as string) == BrokenAscensionBehavior.StatusId) End(e.ActorId);
                else if (e.Type == TacticsGame.Core.EventType.Death && e.TargetId != null) End(e.TargetId);
            }
            foreach (var pair in ascended)
            {
                var view = Director.FindView(pair.Key);
                if (view == null) continue;
                var a = pair.Value;
                if (!a.HasBase) { a.BaseScale = view.transform.localScale; a.HasBase = true; }
                float k = Mathf.Clamp01((clock - a.Since) / Mathf.Max(0.01f, GrowSeconds));
                k = k * k * (3f - 2f * k);
                view.transform.localScale = a.BaseScale * Mathf.Lerp(1f, Grow, k);
                if (a.Aura == null) a.Aura = BuildAura(view);
            }
        }

        /// <summary>The status is gone (or the unit): back to its own size, the aura out.</summary>
        private void End(string unitId)
        {
            Ascended a;
            if (!ascended.TryGetValue(unitId, out a)) return;
            Restore(unitId, a);
            ascended.Remove(unitId);
        }

        private void Restore(string unitId, Ascended a)
        {
            var view = Director != null ? Director.FindView(unitId) : null;
            if (view != null && a.HasBase) view.transform.localScale = a.BaseScale;
            if (a.Aura != null) Destroy(a.Aura.gameObject);
        }

        private void Clear()
        {
            foreach (var pair in ascended) Restore(pair.Key, pair.Value);
            ascended.Clear();
            scanned = 0;
            lastClock = 0f;
        }

        private void OnDestroy() { Clear(); }

        /// <summary>The crackle: quick golden sparks and streaks leaping off the body every which way, jittered by noise.</summary>
        private ParticleSystem BuildAura(UnitView view)
        {
            var go = new GameObject("AscensionAura");
            go.layer = view.gameObject.layer;
            go.transform.SetParent(view.transform, false);
            go.transform.localPosition = Vector3.up * 1f;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.35f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.12f);
            main.startColor = new ParticleSystem.MinMaxGradient(Gold, Color.Lerp(Gold, Color.white, 0.7f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;
            var emission = ps.emission;
            emission.rateOverTime = 70f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 6, 14, 0, 0.18f) });   // the crackle: snaps of sparks
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.65f;
            shape.radiusThickness = 0.3f;
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 3f;
            noise.frequency = 6f;
            noise.scrollSpeed = 2f;
            noise.quality = ParticleSystemNoiseQuality.Low;
            var colour = ps.colorOverLifetime;
            colour.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Gold, 0.4f), new GradientColorKey(Gold, 1f) },
                         new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.6f), new GradientAlphaKey(0f, 1f) });
            colour.color = fade;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;   // streaks, like arcs of energy
            renderer.velocityScale = 0.08f;
            renderer.lengthScale = 1.5f;
            renderer.sharedMaterial = Material();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            ps.Play();
            return ps;
        }

        /// <summary>Additive glow, so the sparks read bright.</summary>
        private Material Material()
        {
            if (material != null) return material;
            var shader = Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            material = new Material(shader) { name = "AscensionAura" };
            if (shader.name.Contains("Universal"))
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 2f);   // additive
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
                material.SetInt("_ZWrite", 0);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            const int size = 16;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f)) / (size / 2f);
                    float v = Mathf.Clamp01(1f - d);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, v * v));
                }
            tex.Apply();
            material.mainTexture = tex;
            return material;
        }
    }
}
