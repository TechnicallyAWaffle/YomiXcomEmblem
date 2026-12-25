using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A close look at one enemy: clicked while orders are being given and nothing is being aimed (PlayerOrdersUI), the camera
    /// glides in on it, the scene darkens around it (FocusedView) and its abilities are listed down the right side
    /// (BattleHUD.Inspect): its own first, the ones every unit has (Block, Dash) folded away under them. Any press
    /// (GameInput.Inspect.Close) ends it, and does nothing else: the camera glides back to where it was. The wheel scrolls
    /// the list.
    /// </summary>
    public class EnemyInspector : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            orders = s.Orders;
            director = s.Director;
            rig = s.CameraRig;
            cam = s.Camera;
            hud = s.Hud;
            focus = s.Focus;
        }

        [Tooltip("How far the camera is from the enemy (metres).")]
        [Min(2f)] public float Distance = 8f;
        [Tooltip("Real seconds the darkening (Focused View) takes, in and out.")]
        [Min(0.01f)] public float FadeSeconds = 0.35f;
        [Tooltip("Panel units the list scrolls per notch of the wheel.")]
        public float ScrollStep = 90f;

        private PlayerOrdersUI orders;
        private PlaybackDirector director;
        private TacticsCamera rig;
        private Camera cam;
        private BattleHUD hud;
        private FocusedView focus;

        private TacticsCamera.Pose before;
        private Unit orderer;      // who was being ordered: the look ends if that changes
        private UnitView view;     // the enemy (until the scene is bright again)
        private float dark;
        private int openedFrame;

        /// <summary>Is an enemy being looked at? The battle's other controls are off meanwhile.</summary>
        public bool Open { get; private set; }

        /// <summary>Look at 'enemy'.</summary>
        public void Show(Unit enemy, BattleSimulation sim)
        {
            var v = director != null && enemy != null ? director.FindView(enemy.Id) : null;
            if (Open || v == null || rig == null || hud == null) return;
            Open = true;
            openedFrame = Time.frameCount;
            orderer = orders.OrderingUnit;
            UiModal.InputHeld = true;
            view = v;
            List<TipContent> universal;
            var own = Abilities(enemy, sim, out universal);
            hud.Inspect(enemy.DisplayName, own, universal);

            before = rig.Target;
            var to = before;
            to.Distance = Distance;
            // The unit's middle in the middle of what the list leaves free: the view is moved aside by half the list's share.
            float halfWidth = Distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * cam.aspect;
            to.Focus = v.transform.position + Vector3.up * (enemy.BodyHeight * 0.5f) + Quaternion.Euler(0f, to.Yaw, 0f) * Vector3.right * (halfWidth * hud.InspectShare);
            rig.GlideTo(to);
        }

        private void Close()
        {
            if (!Open) return;
            Open = false;
            UiModal.InputHeld = false;
            if (hud != null) hud.Inspect(null, null, null);
            if (rig != null) rig.GlideTo(before);
        }

        private void Update()
        {
            if (Open)
            {
                var keys = GameInput.Inspect;
                bool over = orders.OrderingUnit != orderer || view == null || view.IsDead || UiModal.Open;
                if (over || (Time.frameCount > openedFrame && keys.Close.WasPressedThisFrame() && !AbilityDetails.Pressed)) Close();
                else hud.ScrollInspect(-keys.Scroll.ReadValue<float>() * ScrollStep);
            }
            if (Open || dark > 0f)
            {
                dark = Mathf.MoveTowards(dark, Open ? 1f : 0f, Time.unscaledDeltaTime / FadeSeconds);
                if (focus != null) focus.Show(this, new[] { view }, dark);
                if (!Open && dark <= 0f) view = null;
            }
        }

        private void LateUpdate()
        {
            if (Open) UnitHighlighter.RequestSilhouette(view, Palette.Enemy);   // behind cover, it still shows
        }

        private void OnDisable()
        {
            Close();
            dark = 0f;
            if (focus != null) focus.Release(this);
        }

        /// <summary>Everything the unit can do, as the orders' ability popups show it: its own abilities (the basic attack
        /// first, its moves last), then its passives. 'universal': the ones every unit has (its definition's Universal guard,
        /// and Dash), listed apart.</summary>
        public static List<TipContent> Abilities(Unit unit, BattleSimulation sim, out List<TipContent> universal)
        {
            string passive = GameText.Get("hud.inspect.passive", "passive");
            var list = new List<TipContent>();
            var moves = new List<TipContent>();
            var passives = new List<TipContent>();
            universal = new List<TipContent>();
            var d = unit.Definition;
            foreach (var a in unit.Actions)
            {
                if (a == null) continue;
                var tip = TipContent.For(a, unit, sim, a.InnatePassive ? passive : null);
                if (a.InnatePassive) passives.Add(tip);
                else if (d != null && (a == d.Universal || a == d.Dash)) universal.Add(tip);
                else if (OrderInputState.IsMove(a)) moves.Add(tip);
                else if (a.Id == unit.BasicAttackId) list.Insert(0, tip);
                else list.Add(tip);
            }
            // What isn't among its own actions: the ability it gives the squad near it (Overwrite), the one it casts instead of dying (ANAMNESIS).
            if (d != null && d.ProximityAction != null) list.Add(TipContent.For(d.ProximityAction, unit, sim, GameText.Get("hud.inspect.proximity", "used on it, up close")));
            if (d != null && d.LastStandAction != null) list.Add(TipContent.For(d.LastStandAction, unit, sim, GameText.Get("hud.inspect.last_stand", "when struck down")));
            if (unit.Passives != null)
                foreach (var id in unit.Passives)
                    if (!PassiveDisplay.IsHidden(id)) passives.Add(new TipContent { Title = PassiveDisplay.NameOf(id), Tag = passive, Body = PassiveDisplay.DescriptionOf(id) });
            list.AddRange(moves);
            list.AddRange(passives);
            return list;
        }
    }
}
