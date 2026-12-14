using UnityEngine;
using UnityEngine.Rendering;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Planning Mode's ghost: a see-through copy of the unit giving orders that acts its queued plan out in real time, from
    /// the fork the plan was played out in (OrderInputState.Preview: BattleSimulation.PredictPlan), holds its end a moment,
    /// then starts over. Only the copy moves: the battle and its views stay as they are. Each order added to the plan makes
    /// a new preview, and the ghost goes on to the longer plan. Made and driven by the order panel (PlayerOrdersUI); it has
    /// no colliders, so a click never picks it.
    /// </summary>
    public class PlanGhost
    {
        /// <summary>Real seconds the ghost holds the plan's end before starting over.</summary>
        public float LoopPause = 0.75f;

        private readonly PlaybackDirector director;
        private Material material;
        private UnitView view, source;
        private PlanPreview preview;
        private Unit start;
        private float clock, heldSince = -1f;
        private int next;

        public PlanGhost(PlaybackDirector director) { this.director = director; }

        /// <summary>The ghost's own view (null: none shown): Planning Mode leaves it unfaded (SceneDim.Spare).</summary>
        public UnitView View { get { return view; } }

        /// <summary>Is a ghost acting a plan out?</summary>
        public bool Showing { get { return view != null && preview != null; } }

        /// <summary>Act 'p' out on a copy of 'from' (the unit's view), starting from 'unit' as it stands now. The preview it is
        /// already showing carries on where it is.</summary>
        public void Show(PlanPreview p, UnitView from, Unit unit)
        {
            if (p == null || from == null || unit == null || director == null) { Hide(); return; }
            if (p == preview && from == source && view != null) return;
            if (from != source || view == null) Build(from);
            if (view == null) return;
            preview = p;
            start = unit.Snapshot();
            Restart();
        }

        /// <summary>No plan to show: the ghost goes.</summary>
        public void Hide()
        {
            if (view != null) Object.Destroy(view.gameObject);
            view = null; source = null; preview = null; start = null;
        }

        /// <summary>The battle scene is going: the ghost and its material go.</summary>
        public void Dispose()
        {
            Hide();
            if (material != null) Object.Destroy(material);
            material = null;
        }

        /// <summary>Each frame, in real seconds (the battle is held while orders are given).</summary>
        public void Tick(float dt)
        {
            if (view == null || preview == null) return;
            if (heldSince >= 0f)
            {
                if (Time.unscaledTime - heldSince >= LoopPause) Restart();
                return;
            }
            clock = Mathf.Min(clock + dt, preview.EndsAt);
            Dispatch();
            if (clock >= preview.EndsAt - 1e-4f) heldSince = Time.unscaledTime;
        }

        private void Restart()
        {
            heldSince = -1f;
            clock = preview.StartsAt;
            next = preview.FirstEvent;
            view.ResetTo(start);
        }

        /// <summary>The fork's events up to the ghost's clock that are about its unit, played on the copy. The unit a windup
        /// faces is read from the battle's own view (it stands where the fork has it: everyone else did nothing).</summary>
        private void Dispatch()
        {
            var events = preview.Branch.Timeline.Events;
            string id = preview.UnitId;
            while (next < events.Count && events[next].SimTime <= clock + 1e-4f)
            {
                var evt = events[next++];
                bool acts = evt.ActorId == id, struck = evt.TargetId == id;
                if (!acts && !struck) continue;
                UnitViewEvents.Play(evt, acts ? view : null, struck ? view : null, struck ? view : director.FindView(evt.TargetId));
            }
        }

        /// <summary>A copy of 'from': its model and look, see-through in the plan's colour, with nothing on it but the view
        /// (no colliders, no other behaviours), animating in real time on the ghost's own clock.</summary>
        private void Build(UnitView from)
        {
            Hide();
            var go = Object.Instantiate(from.gameObject, from.transform.position, from.transform.rotation, from.transform.parent);
            go.name = from.gameObject.name + " (plan ghost)";
            int ignore = LayerMask.NameToLayer("Ignore Raycast");
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "HighlightShell") { Object.Destroy(t.gameObject); continue; }   // the real one's outline shells
                if (ignore >= 0) t.gameObject.layer = ignore;
            }
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            foreach (var b in go.GetComponentsInChildren<MonoBehaviour>(true)) if (!(b is UnitView)) b.enabled = false;
            foreach (var a in go.GetComponentsInChildren<Animator>(true)) a.updateMode = AnimatorUpdateMode.UnscaledTime;
            var m = Material();
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (m == null || r.forceRenderingOff) continue;   // a model's hidden capsule stays hidden
                var mats = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                for (int i = 0; i < mats.Length; i++) mats[i] = m;
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            view = go.GetComponent<UnitView>();
            if (view == null) { Object.Destroy(go); return; }
            view.Director = director;
            view.Vfx = null;
            view.ClockOverride = () => clock;
            source = from;
        }

        private Material Material()
        {
            if (material != null) return material;
            var shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null) return null;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, name = "Plan ghost" };
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_Cull", (int)CullMode.Back);
            material.SetInt("_ZWrite", 1);
            material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            material.renderQueue = (int)RenderQueue.Transparent;
            material.SetColor("_Color", Palette.PlanGhost);
            return material;
        }
    }
}
