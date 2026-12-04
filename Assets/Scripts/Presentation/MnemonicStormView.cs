using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Draws the storms units carry (UnitDefinition.StormRadius: Convergence's Mnemonic Storm) from the timeline's StormChanged
    /// events: a hurricane of translucent smoky streaks wheeling round the unit out to the storm's edge, gone while an Unravel
    /// has blown it away. The streaks fade out close to the camera (so a camera inside the storm still sees the battle) and
    /// none show in the tactical view. CombatVfx adds it to itself.
    /// </summary>
    public class MnemonicStormView : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Director = s.Director;
        }

        public PlaybackDirector Director;
        [Tooltip("Within this many metres of the camera a streak is invisible...")]
        public float NearFade = 5f;
        [Tooltip("... and from this many on, fully shown.")]
        public float FarFade = 12f;
        public Color StormColor = new Color(0.72f, 0.75f, 0.85f, 0.28f);
        [Tooltip("Streaks born per second for each metre of the storm's radius.")]
        public float RatePerMetre = 12f;

        private class Storm { public string UnitId; public float Radius; public bool Active; public ParticleSystem System; }

        private readonly Dictionary<string, Storm> storms = new Dictionary<string, Storm>();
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
                if (e.Type != TacticsGame.Core.EventType.StormChanged || e.ActorId == null) continue;
                var info = (StormInfo)e.Payload;
                Storm s;
                if (!storms.TryGetValue(e.ActorId, out s)) storms[e.ActorId] = s = new Storm { UnitId = e.ActorId };
                s.Radius = info.Radius;
                s.Active = info.Active;
            }
            bool tactical = TacticalView.On;
            foreach (var s in storms.Values)
            {
                var view = Director.FindView(s.UnitId);
                bool show = s.Active && !tactical && view != null && !view.IsDead;
                if (show && s.System == null) s.System = Build(s.Radius);
                if (s.System == null) continue;
                if (show) s.System.transform.position = view.transform.position;
                var emission = s.System.emission;
                emission.enabled = show;
                var r = s.System.GetComponent<ParticleSystemRenderer>();
                if (r != null) r.enabled = !tactical;   // the tactical view: nothing of it at all
            }
        }

        private void Clear()
        {
            foreach (var s in storms.Values) if (s.System != null) Destroy(s.System.gameObject);
            storms.Clear();
            scanned = 0;
            lastClock = 0f;
        }

        private void OnDestroy() { Clear(); }

        /// <summary>The hurricane: streaks born on a flat disc out to 'radius', drifting up while wheeling round its centre.</summary>
        private ParticleSystem Build(float radius)
        {
            var go = new GameObject("MnemonicStorm");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4.5f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
            main.startColor = StormColor;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;   // the storm goes where its unit goes
            main.maxParticles = Mathf.RoundToInt(radius * RatePerMetre * 5f);
            var emission = ps.emission;
            emission.rateOverTime = radius * RatePerMetre;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = radius;
            shape.radiusThickness = 1f;
            shape.rotation = new Vector3(-90f, 0f, 0f);   // flat on the ground
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.Local;
            velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.y = new ParticleSystem.MinMaxCurve(0.3f, 1.6f);
            velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            // Every orbital curve in the same mode (two constants), as Unity requires.
            velocity.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.orbitalY = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);   // wheeling round
            velocity.orbitalZ = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.radial = new ParticleSystem.MinMaxCurve(-0.4f, 0.1f);
            var colour = ps.colorOverLifetime;
            colour.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
            colour.color = fade;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;   // smoky lines along the way they fly
            renderer.velocityScale = 1.2f;
            renderer.lengthScale = 4f;
            renderer.sharedMaterial = Material();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            ps.Play();
            return ps;
        }

        /// <summary>URP's particle shader with its camera fading on (near the camera, the streaks fade out); a plain sprite
        /// shader if it is missing.</summary>
        private Material Material()
        {
            if (material != null) return material;
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            bool urp = shader != null;
            if (!urp) shader = Shader.Find("Sprites/Default");
            material = new Material(shader) { name = "MnemonicStorm" };
            if (urp)
            {
                material.SetFloat("_Surface", 1f);   // transparent
                material.SetFloat("_Blend", 0f);     // alpha
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                material.SetFloat("_CameraFadingEnabled", 1f);
                material.SetFloat("_CameraNearFadeDistance", NearFade);
                material.SetFloat("_CameraFarFadeDistance", FarFade);
                material.SetVector("_CameraFadeParams", new Vector4(NearFade, 1f / Mathf.Max(0.01f, FarFade - NearFade), 0f, 0f));
                material.EnableKeyword("_FADING_ON");
            }
            material.mainTexture = Streak();
            return material;
        }

        /// <summary>A soft streak: bright down the middle, fading to the edges and the ends.</summary>
        private static Texture2D Streak()
        {
            const int w = 16, h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float across = 1f - Mathf.Abs((x + 0.5f) / w * 2f - 1f), along = 1f - Mathf.Abs((y + 0.5f) / h * 2f - 1f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, across * across * Mathf.Sqrt(along)));
                }
            tex.Apply();
            return tex;
        }
    }
}
