using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using InputAction = UnityEngine.InputSystem.InputAction;
using Mode = TacticsGame.Presentation.OrderMode;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Bare-bones IMGUI order panel. While the world is held, it walks the pending decisions one unit at a time:
    ///   Action decision: pick an action (then click a target / point), Move (click the ground), Dash, Focus (a wait that sheds strain) or Auto.
    ///                    Unit targets must be in line of sight from where the unit will be; aiming a move highlights
    ///                    the units in sight from the destination.
    ///                    Hold Shift while clicking moves to lay waypoints: the walk goes through each in turn, without
    ///                    stopping. A click without Shift (a last move, or an ability, planned from the last waypoint) or
    ///                    Confirm sends it.
    ///                    Player units still walking can also be stopped here, for a strain cost.
    ///   Dodge dash:      click any point inside the dash ring (or a compass button for a full-range dash).
    /// Keys: 1-0 abilities, F move, G dash, hold Space focus, Enter confirm, Backspace undo, Z re-center, Esc / right-click back
    /// (a right-drag rotates the camera instead). The camera glides to each unit as it comes up for orders. Ground markers show the unit, its plan, ranges and targets.
    /// Transcend: holding an ability that can be Transcended (its key or its button) for TranscendHoldSeconds picks its
    /// Transcended version (extra strain) instead; a quick press is the normal one. The screen darkens as the hold builds
    /// and stays dark while the Transcended ability is aimed.
    /// Replace with real UI later.
    /// </summary>
    public class PlayerOrdersUI : PlayerInputProvider, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Context = s.Context;
            Camera = s.Camera;
            CameraRig = s.CameraRig;
            Director = s.Director;
            predictionView = s.Prediction;
        }

        public BattleContext Context;
        public Camera Camera;
        public float WaitSeconds = 0.5f;
        public float RaycastDistance = 500f;
        [Tooltip("The tactical camera rig; found automatically if left empty.")]
        public TacticsCamera CameraRig;
        [Tooltip("Center the camera on each unit (and reset its rotation) when it is ready for orders.")]
        public bool FocusOnReadyUnit = true;

        [Header("Hold Space to focus")]
        public PlaybackDirector Director;
        [Tooltip("Battle seconds each step of a held wait lasts; the unit is re-ordered to wait again while Space stays down.")]
        public float HoldWaitStep = 0.1f;
        [Tooltip("Playback speed while Space is held.")]
        [Range(0.05f, 1f)] public float HoldPlaybackSpeed = 0.35f;

        [Header("Top row icons")]
        [Tooltip("The Move button's picture, drawn in place of its name. Empty: the name is shown. (Abilities' pictures are their ActionDefinition.Icon.)")]
        public Texture2D MoveIcon;
        [Tooltip("The Focus button's picture (a Makina's Wait too). Empty: the name is shown.")]
        public Texture2D FocusIcon;
        [Tooltip("Height of the ability buttons (every row), in UI pixels: taller gives the icons more room.")]
        [Min(32f)] public float ButtonHeight = 68f;

        [Header("Markers")]
        public Color SelectionColor = new Color(1f, 0.9f, 0.3f, 0.9f);
        [Tooltip("Seconds the left button is held while picking a target before the ability is aimed freely that way instead.")]
        public float FreeAimSeconds = 1f;
        public Color FreeAimColor = new Color(1f, 0.75f, 0.35f, 0.9f);   // the free-aim cone while it fills
        public Color GatherColor = new Color(0.55f, 0.85f, 1f, 0.85f);   // who an ability takes along (Stride In Unison)
        public Color RangeColor = new Color(1f, 1f, 1f, 0.35f);
        [Tooltip("The area around the unit an ability with no aiming hits, shown while its button is hovered.")]
        public Color AreaPreviewColor = new Color(1f, 0.6f, 0.35f, 0.6f);
        public Color PlanColor = new Color(0.4f, 0.85f, 1f, 0.9f);
        public Color ValidTargetColor = new Color(0.35f, 1f, 0.45f, 0.9f);
        public Color InvalidTargetColor = new Color(1f, 0.35f, 0.3f, 0.6f);
        public Color ComboColor = new Color(1f, 0.75f, 0.15f, 0.95f);
        public Color HoldColor = new Color(1f, 0.85f, 0.4f, 0.75f);   // out of range: ordering it chases (melee) or queues (ranged)
        public Color FollowupColor = new Color(1f, 0.8f, 0.25f, 1f);   // the follow-up its own key re-casts
        public Color LinkedColor = new Color(0.3f, 0.85f, 1f, 1f);     // a linked ability open now (straight after the one linking to it)
        [Tooltip("Picking a move: enemies (and allies) the unit would have line of sight to from the destination.")]
        public Color SightEnemyColor = new Color(1f, 0.45f, 0.35f, 0.95f);
        public Color SightAllyColor = new Color(0.4f, 0.75f, 1f, 0.8f);

        [Header("Transcend")]
        [Header("Prediction (hold right-click while targeting)")]
        [Tooltip("Real seconds right-click must be held (still: a drag turns the camera) while aiming an ability before its prediction plays.")]
        public float PredictHoldSeconds = 0.25f;
        [Tooltip("Battle seconds the prediction runs past the order's impact (shown slowed, for as long as it is held).")]
        public float PredictTailSeconds = 3f;

        [Tooltip("Seconds an ability's key or button must be held to Transcend it (and the Focus button, for a long Focus).")]
        public float TranscendHoldSeconds = 0.4f;
        [Tooltip("Holding the Focus button (with the mouse, as long as a Transcend) orders a Focus this long instead, which can be " +
                 "stopped early from another unit's turn.")]
        public float LongFocusSeconds = 5f;
        public Color TranscendColor = new Color(0.85f, 0.6f, 1f, 1f);

        [Header("Impact")]
        [Tooltip("The stripe down the right edge of a damaging ability's button: light impact.")]
        public Color LightImpactColor = new Color(0.35f, 0.6f, 1f, 1f);
        [Tooltip("The stripe down the right edge of a damaging ability's button: heavy impact.")]
        public Color HeavyImpactColor = new Color(1f, 0.3f, 0.25f, 1f);

        /// <summary>The orders as state and rules (mode, plan, decisions waiting): this component reads the input and the
        /// world into it and draws it.</summary>
        public readonly OrderInputState State = new OrderInputState();
        private OrderInputState S { get { return State; } }

        private readonly List<Vector3> pathScratch = new List<Vector3>();
        private BattleSimulation sim { get { return S.Sim; } }
        // A held ability button/key that may become a Transcend: what, which key (None = the mouse), since when.
        private ActionDefinition holdDef;
        private InputAction holdKey;   // the key an ability is held on (null: the mouse)
        private float holdStart, transcendFlashUntil;
        private bool holdFired;
        private Rect panelRect;
        private WorldMarkers markers;
        private Unit hovered;
        private bool hoverOnGround;
        private Vector3 hoverPoint;

        private bool Active { get { return S.Active; } }
        private Camera Cam { get { return Camera != null ? Camera : Camera.main; } }
        private Unit Current { get { return S.Current; } }

        private void Awake()
        {
            S.WaypointHeld = () => GameInput.Orders.Queue.IsPressed();   // read from the device, so it holds for orders from Update too
            S.Began += () => { holdDef = null; if (FocusOnReadyUnit) FocusCurrent(); };
            S.Transcended += () => transcendFlashUntil = Time.unscaledTime + 0.3f;
            markers = new WorldMarkers(transform);
        }

        /// <summary>The unit giving orders now (null when nobody is), and the battle (for UnitPanel).</summary>
        public Unit OrderingUnit { get { return Active ? Current : null; } }
        public BattleSimulation Sim { get { return sim; } }

        public override void RequestDecisions(BattleSimulation sim, IReadOnlyList<DecisionRequest> requests, System.Action onComplete)
        {
            S.Request(sim, requests, onComplete);
        }

        public override void CancelDecisions() { S.Cancel(); }

        private TacticsCamera Rig { get { return CameraRig; } }

        private void FocusCurrent()
        {
            var u = Current;
            if (u == null || Rig == null) return;
            // Redirecting Soulseeker's bullet: the camera follows the bullet (the unit it is in), not the shooter.
            // Locked: the player's camera controls wait until the unit is centred.
            if (S.Redirecting && u.Channel != null) { var b = sim.GetUnit(u.Channel.Action.TargetUnitId); Rig.FocusOn(b != null ? b.Position : u.Channel.Action.TargetPos, false, true); return; }
            Rig.FocusOn(u.Position, false, true);   // centred on the unit, the view turned the way the player left it
        }

        /// <summary>
        /// Every frame the orders take the keys (GameInput.Orders, in this order): Back (Esc), Confirm (Enter, with a plan),
        /// then the hotkeys. Not while a tutorial popup is up, the UI is hidden (Alt), or nobody is giving orders.
        /// </summary>
        private void UpdateKeys()
        {
            if (Suspended || UiDeclutter.On || !Active) return;
            var unit = Current;
            if (unit == null) return;
            var keys = GameInput.Orders;
            if (GameInput.Take(keys.Back)) { S.Back(); return; }
            if (S.Mode == Mode.ChooseAction && S.Plan.Count > 0 && GameInput.Take(keys.Confirm)) { S.ConfirmPlan(); return; }
            foreach (var key in Hotkeys())
                if (GameInput.Take(key) && HandleHotkey(unit, key)) return;
        }

        /// <summary>The order hotkeys, in the order they are checked: re-center, move, undo, dash, then the ability slots.</summary>
        private static IEnumerable<InputAction> Hotkeys()
        {
            var keys = GameInput.Orders;
            yield return keys.Recenter; yield return keys.Move; yield return keys.Undo; yield return keys.Dash;
            for (int i = 0; i < GameInput.AbilitySlots; i++) yield return GameInput.AbilitySlot(i);
        }

        /// <summary>Ability slot keys pick the matching ability button (1-0, -, =, [, ], \ by default); Move, Undo, Recenter.</summary>
        private bool HandleHotkey(Unit unit, InputAction key)
        {
            var keys = GameInput.Orders;
            if (key == keys.Recenter) { FocusCurrent(); return true; }
            if (S.Mode == Mode.PickDash) return false;
            if (S.Releasing)
            {
                // A charge can only be released, kept going, or walked on with (F: slowed, charging on until the walk ends).
                if (key == keys.Move && S.Mode != Mode.PickMove && !unit.IsRooted && !unit.IsMakina) { S.Mode = Mode.PickMove; S.Message = null; return true; }
                return AbilitySlot(key) >= 0 || key == keys.Move;
            }
            if (S.Redirecting) return false;   // pick a target or stop (Esc)
            if (S.Mode == Mode.Mesmer)
            {
                if (key == keys.Ability1) { S.MesmerStrike(unit); return true; }
                if (key == keys.Ability2) { S.MesmerStop(unit); return true; }
                return false;
            }
            if (unit.Grapple != null)
            {
                // Holding someone: keep headbutting, throw, or move (carrying them). Nothing else.
                bool awaiting = sim.Grapples.AwaitingThrow(unit);
                if (S.Mode == Mode.Grapple && !awaiting && key == keys.Ability1) { S.GrappleHold(unit); return true; }
                if (S.Mode == Mode.Grapple && key == keys.Ability2) { S.GrappleThrow(unit, ThrowAim()); return true; }
                if (key == keys.Move && !awaiting) { S.Mode = Mode.PickMove; S.Selected = null; S.Message = null; return true; }
                return false;
            }

            int slot = AbilitySlot(key);
            var slots = OrderInputState.Slots(unit);
            if (slot >= 0 || key == keys.Dash)
            {
                var def = key == keys.Dash ? OrderInputState.DashOf(unit) : slot < slots.Count ? slots[slot] : null;
                if (def == null) return slot >= 0;
                if (holdDef == def && holdKey == key) return true;   // the key repeating while it is held
                bool usable; string why;
                S.ActionDetail(unit, def, out usable, out why);
                if (!usable) { S.Message = GameText.Format("orders.notice.cant_use", "{0}: can't use now ({1})", def.DisplayName, why); return true; }
                if (S.CanTranscendNow(def)) { BeginHold(def, key); return true; }   // acts on release, or Transcends if held
                S.PressAbility(unit, def);
                return true;
            }
            if (key == keys.Move)
            {
                    if (unit.IsMakina) { S.Message = GameText.Get("orders.notice.makina_cant_move", "A Makina can't move."); return true; }
                    if (S.Plan.Count == 0 && unit.IsRooted) { S.Message = GameText.Get("orders.notice.immobilized", "Can't move: immobilized"); return true; }
                    S.Mode = Mode.PickMove; S.Selected = null; S.Message = null;
                    return true;
            }
            if (key == keys.Undo) return S.Undo();
            return false;
        }

        // ------------------------------------------------------------------ Transcend (hold to)

        private void BeginHold(ActionDefinition def, InputAction key)
        {
            holdDef = def;
            holdKey = key;
            holdStart = Time.unscaledTime;
            holdFired = false;
        }

        private float HoldProgress { get { return holdDef != null && !holdFired ? Mathf.Clamp01((Time.unscaledTime - holdStart) / Mathf.Max(0.05f, TranscendHoldSeconds)) : 0f; } }

        /// <summary>
        /// Every frame while an ability is held: held long enough, it is Transcended; let go before that, it is a normal
        /// press. Reads the key/mouse directly, so a release the GUI never saw still counts.
        /// </summary>
        private void UpdateHold(Unit unit)
        {
            if (holdDef == null) return;
            if (unit == null || !unit.Actions.Contains(holdDef)) { holdDef = null; return; }
            bool down = holdKey != null ? holdKey.IsPressed() : GameInput.Orders.Select.IsPressed();
            if (!holdFired && HoldProgress >= 1f)
            {
                holdFired = true;
                S.Transcend(unit, holdDef);
            }
            else if (!down)
            {
                var def = holdDef;
                bool fired = holdFired;
                holdDef = null;
                if (!fired) S.PressAbility(unit, def);
            }
        }

        // ------------------------------------------------------------------ prediction (hold right-click while aiming)

        private PredictionView predictionView;
        private float rightHeldSince = -1f;
        private Vector3 rightHeldAt;
        private bool suppressBack, cameraHeld;

        /// <summary>Is a prediction showing (or fading back to the battle)?</summary>
        public bool Predicting { get { return predictionView != null && predictionView.Active; } }

        /// <summary>
        /// Every frame: right-click held still for PredictHoldSeconds while aiming an ability (or releasing a charge) plays the
        /// order the cursor would give (PredictedOrder) as a prediction (BattleSimulation.Predict, shown by PredictionView);
        /// letting go ends it. A quick right-click still backs out, and a right-drag still turns the camera.
        /// </summary>
        private void UpdatePrediction(Unit unit)
        {
            if (Predicting)
            {
                if (!GameInput.Orders.Context.IsPressed()) predictionView.End();
                return;
            }
            if (cameraHeld && Rig != null) { Rig.InputEnabled = true; cameraHeld = false; }   // the prediction is over: the camera is the player's again
            if (Suspended || unit == null || !Active || S.Mode != Mode.PickTarget || S.Selected == null) { rightHeldSince = -1f; return; }
            if (GameInput.Orders.Context.WasPressedThisFrame()) { rightHeldSince = Time.unscaledTime; rightHeldAt = GameInput.PointerPosition; }
            if (rightHeldSince < 0f) return;
            if (!GameInput.Orders.Context.IsPressed() || (GameInput.PointerPosition - rightHeldAt).magnitude > 6f) { rightHeldSince = -1f; return; }   // a click, or a camera drag
            if (Time.unscaledTime - rightHeldSince < PredictHoldSeconds) return;
            rightHeldSince = -1f;
            var order = PredictedOrder(unit);
            if (order == null) { S.Message = GameText.Get("orders.notice.predict_aim", "Aim at a target to see a prediction."); return; }
            var p = sim.Predict(order, S.Pending, PredictTailSeconds);
            if (p == null) return;
            if (predictionView == null) return;   // no PredictionView on the battle root
            predictionView.Begin(p);
            suppressBack = true;   // this right-click's release ends the prediction, not the aiming
            if (Rig != null && Rig.InputEnabled) { Rig.InputEnabled = false; cameraHeld = true; }
        }

        /// <summary>The order a left-click would give now while aiming 'selected' (the hovered unit, or the point under the
        /// cursor; a charge's release), for a prediction. Null if the cursor isn't on anything it could be given at.</summary>
        private UnitCommand PredictedOrder(Unit unit)
        {
            if (S.Releasing)
                return S.Selected.Targeting == TargetType.Position ? UnitCommand.ReleaseCharge(unit.Id, null, hoverPoint)
                     : hovered != null ? UnitCommand.ReleaseCharge(unit.Id, hovered.Id, hovered.Position) : null;
            switch (S.Selected.Targeting)
            {
                case TargetType.Self:
                case TargetType.None:
                    return UnitCommand.UseAction(unit.Id, S.Selected, unit.Id).Transcended(S.SelectedTranscend);
                case TargetType.Position:
                {
                    if (!hoverOnGround && hovered == null) return null;
                    var at = UnitCommand.UseActionAt(unit.Id, S.Selected, hovered != null ? hovered.Position : hoverPoint).Transcended(S.SelectedTranscend);
                    if (ActionBehaviors.Get(S.Selected.BehaviorId).Rotatable(S.Selected)) at.Facing = S.PlaceFacing(S.PlannedPosition(unit), at.TargetPos);
                    return at;
                }
                default:
                    if (hovered == null) return null;
                    string why;
                    return (sim.CanUse(unit, S.Selected, hovered, out why) ? UnitCommand.UseAction(unit.Id, S.Selected, hovered.Id)
                                                                         : UnitCommand.UseActionWhenInRange(unit.Id, S.Selected, hovered.Id)).Transcended(S.SelectedTranscend);
            }
        }

        /// <summary>A Focus order (BattleSimulation.StartWait): the usual short one, or a long one (a held Focus button) that the
        /// stop menu can cut short.</summary>
        private void OrderFocus(Unit unit, bool longFocus = false)
        {
            float seconds = longFocus ? LongFocusSeconds : WaitSeconds;
            S.AddOrder(UnitCommand.Wait(unit.Id, seconds, longFocus), (unit.IsMakina ? GameText.Format("orders.plan.wait", "Wait {0:0.00}s", seconds) : GameText.Format("orders.plan.focus", "Focus {0:0.00}s", seconds)), S.PlannedPosition(unit));
        }

        // Holding the Focus button with the mouse: real time it went down (-1: not held). Let go before TranscendHoldSeconds and
        // it is the usual Focus; keep holding and it is a LongFocusSeconds one.
        private float focusHoldStart = -1f;
        private float FocusHoldProgress { get { return focusHoldStart >= 0f ? Mathf.Clamp01((Time.unscaledTime - focusHoldStart) / Mathf.Max(0.05f, TranscendHoldSeconds)) : 0f; } }

        /// <summary>Every frame while the Focus button is held (reads the mouse directly, so a release the GUI never saw counts).</summary>
        private void UpdateFocusHold(Unit unit)
        {
            if (focusHoldStart < 0f) return;
            if (unit == null || !Active || S.Mode != Mode.ChooseAction) { focusHoldStart = -1f; return; }
            if (FocusHoldProgress >= 1f) { focusHoldStart = -1f; OrderFocus(unit, true); }
            else if (!GameInput.Orders.Select.IsPressed()) { focusHoldStart = -1f; OrderFocus(unit); }
        }

        /// <summary>
        /// While aiming an ability (targeting mode, nothing queued before it): who would use it, the target under the cursor
        /// (if any) and the sim time it would land if ordered now. The battle timeline draws it as a ghost entry.
        /// </summary>
        public bool TryGetTargetingPreview(out Unit unit, out ActionDefinition def, out Unit target, out float resolveAt)
        {
            unit = Current; def = S.Selected; target = hovered; resolveAt = 0f;
            if (unit == null || def == null || (S.Mode != Mode.PickTarget && S.Mode != Mode.PickDestination) || S.Plan.Count > 0) return false;
            if (S.Mode == Mode.PickDestination) target = S.DestinationFor;
            resolveAt = sim.Now + def.Windup / Mathf.Max(0.01f, unit.EffectiveActionSpeed());
            return true;
        }

        /// <summary>While aiming a move (nothing queued before it) at a reachable point: who and when it would be free to act
        /// again (the walk's end). The battle timeline draws it like an aimed ability.</summary>
        public bool TryGetMovePreview(out Unit unit, out float readyAt)
        {
            unit = Current; readyAt = 0f;
            if (unit == null || S.Mode != Mode.PickMove || S.Plan.Count > 0 || moveSeconds < 0f) return false;
            readyAt = sim.Now + moveSeconds;
            return true;
        }

        /// <summary>0-based ability slot whose key 'key' is (GameInput.AbilitySlot); -1 if it isn't one.</summary>
        private static int AbilitySlot(InputAction key)
        {
            for (int i = 0; i < GameInput.AbilitySlots; i++) if (GameInput.AbilitySlot(i) == key) return i;
            return -1;
        }

        /// <summary>The key label on slot 'slot''s button: what its action is bound to now (null past the last slot).</summary>
        private static string SlotKey(int slot) { var a = GameInput.AbilitySlot(slot); return a != null ? GameInput.DisplayFirst(a) : null; }

        private static string FollowupKeyName(Unit unit, ActionDefinition def)
        {
            if (def.BehaviorId == "dash") return "G";
            int slot = OrderInputState.Slots(unit).IndexOf(def);
            string key = slot >= 0 ? SlotKey(slot) : null;
            return key ?? def.DisplayName;
        }

        // ------------------------------------------------------------------ planning from the end of the plan

        // ------------------------------------------------------------------ world picking

        private Unit UnitUnder(RaycastHit hit)
        {
            var view = hit.collider != null ? hit.collider.GetComponentInParent<UnitView>() : null;
            return view != null ? sim.GetUnit(view.UnitId) : null;
        }

        /// <summary>Redirecting: where the bullet is, and which enemies it can go on to (green) or not (red).</summary>
        private void DrawRedirectMarkers(Unit unit)
        {
            var c = unit.Channel;
            if (c == null) return;
            Vector3 bullet = c.Action.TargetPos;
            markers.Circle(bullet, 0.35f, SelectionColor, 0.08f);
            foreach (var other in sim.State.Units)
            {
                if (!other.IsAlive || other.Team == unit.Team) continue;
                string why;
                bool ok = sim.CanRedirect(unit, other, out why);
                bool isHovered = hovered != null && hovered.Id == other.Id;
                markers.Circle(other.Position, other.BodyRadius + 0.3f, ok ? ValidTargetColor : InvalidTargetColor, isHovered ? 0.12f : 0.05f);
                if (isHovered) { Highlight(other, ok ? ValidTargetColor : InvalidTargetColor, true); if (ok) markers.Segment(bullet, other.Position, ValidTargetColor, 0.05f); }
            }
        }

        /// <summary>While aiming an enemy-only (or ally-only) ability, units on the wrong side can't be picked.</summary>
        private bool Pickable(Unit unit, Unit other)
        {
            if (S.Mode == Mode.PickDestination && S.PickingSecond) return S.DestinationFor == null || other.Id != S.DestinationFor.Id;   // the second unit: anyone but the first
            if (S.Mode == Mode.PickDestination) return false;   // a destination is ground: see through everyone
            if (S.Mode != Mode.PickTarget || S.Selected == null) return true;
            if (S.Redirecting) return other.Team != unit.Team;
            if (S.Selected.Targeting == TargetType.Enemy) return other.Team != unit.Team;
            if (S.Selected.Targeting == TargetType.Ally) return BattleSimulation.AllyTargetable(unit, other) && !(S.Selected.CannotTargetSelf && other.Id == unit.Id);
            if (S.Selected.Targeting == TargetType.AnyUnit) return !(S.Selected.CannotTargetSelf && other.Id == unit.Id);
            if (AimingPoint) return other.Team != unit.Team;   // aim through your own side at the enemy behind
            return true;
        }

        /// <summary>Picking the point for a point-targeted ability (not Dash, which goes wherever the ground is).</summary>
        private bool AimingPoint
        {
            get { return S.Mode == Mode.PickTarget && S.Selected != null && S.Selected.Targeting == TargetType.Position && S.Selected.BehaviorId != "dash"; }
        }

        /// <summary>How close (screen pixels at 1080p) the cursor must pass an enemy for a line to lock onto it.</summary>
        public float AimSnapPixels = 40f;

        /// <summary>
        /// Where a point-targeted ability aims, at the elevation the player means: an enemy under the cursor (or, for a line,
        /// one the cursor passes close to) is aimed at its feet, so a line climbs onto the ledge it stands on; otherwise the
        /// ground under the cursor, with a cliff face counting as the top of the block it belongs to.
        /// </summary>
        private Vector3 AimPoint(Unit unit, Vector2 screenPos, RaycastHit hit, Unit picked)
        {
            if (picked != null && picked.Team != unit.Team) return picked.Position;
            if (S.Selected.Shape == AreaShape.Line)
            {
                var snap = EnemyNearCursor(unit, screenPos);
                if (snap != null) return snap.Position;
            }
            return sim.Terrain.NearestFloor(hit.point - hit.normal * 0.05f);
        }

        /// <summary>The visible enemy whose body (feet to head, on screen) passes closest to the cursor, within AimSnapPixels.</summary>
        private Unit EnemyNearCursor(Unit unit, Vector2 screenPos)
        {
            var cam = Cam;
            if (cam == null) return null;
            float best = AimSnapPixels * Screen.height / 1080f;
            Unit found = null;
            foreach (var other in sim.State.Units)
            {
                if (!other.IsAlive || other.Team == unit.Team || !sim.IsTargetableBy(other, unit)) continue;
                Vector3 feet = cam.WorldToScreenPoint(other.Position), head = cam.WorldToScreenPoint(other.Position + Vector3.up * other.BodyHeight);
                if (feet.z <= 0f || head.z <= 0f) continue;
                Vector2 a = feet, b = head, ab = b - a;
                float t = ab.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector2.Dot(screenPos - a, ab) / ab.sqrMagnitude) : 0f;
                float d = Vector2.Distance(screenPos, a + ab * t);
                if (d < best) { best = d; found = other; }
            }
            return found;
        }

        /// <summary>
        /// The world point under the cursor and the unit there, if any. Units that can't be picked right now (yourself and
        /// allies for an enemy-only ability) are see-through, so the ray goes on to the enemy or ground behind them.
        /// </summary>
        private bool PickWorld(Unit unit, Vector2 screenPos, out RaycastHit hit, out Unit picked)
        {
            hit = default(RaycastHit);
            picked = null;
            var cam = Cam;
            if (cam == null) return false;
            Physics.SyncTransforms();   // views were moved by script; colliders must follow before we pick (physics may be frozen)
            var hits = Physics.RaycastAll(cam.ScreenPointToRay(screenPos), RaycastDistance);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                var u = UnitUnder(h);
                if (u != null && (!u.IsAlive || !Pickable(unit, u))) continue;
                hit = h;
                picked = u;
                return true;
            }
            return false;
        }

        private void Highlight(Unit u, Color color, bool pulse = false)
        {
            UnitView view;
            if (Context != null && Context.Registry != null && Context.Registry.TryGetValue(u.Id, out view)) UnitHighlighter.Request(view, color, pulse);
        }

        private static Vector2 GuiToScreen(Vector2 gui) { return UiScale.GuiToScreen(gui); }

        /// <summary>A click at 'screenPos': what is under it (PickWorld), for the orders (OrderInputState.Click).</summary>
        private void HandleWorldClick(Unit unit, Vector2 screenPos)
        {
            RaycastHit hit;
            Unit clicked;
            if (!PickWorld(unit, screenPos, out hit, out clicked)) return;
            var pick = new WorldPick { Unit = clicked, Point = hit.point, Floor = Floor(hit), Destination = DestinationPoint(hit) };
            pick.Aim = S.Mode == Mode.PickTarget && S.Selected != null ? AimPoint(unit, screenPos, hit, clicked) : pick.Floor;
            S.Click(unit, pick);
        }

        /// <summary>The ground the cursor's hit is on, on the floor nearest the hit (TerrainMap.NearestFloor): the ground under a
        /// floating platform where the hit is that ground, the platform's top where it is the platform.</summary>
        private Vector3 Floor(RaycastHit hit) { return sim.Terrain.NearestFloor(hit.point - hit.normal * 0.05f); }

        /// <summary>The walkable point under the cursor for a destination (a cliff face counts as the top of its block).</summary>
        private Vector3 DestinationPoint(RaycastHit hit)
        {
            return sim.WalkablePointNear(sim.Terrain.NearestFloor(hit.point - hit.normal * 0.05f));   // under a floating platform: that ground
        }

        /// <summary>Where a throw would be aimed: the unit or ground under the cursor (null: none, throw the way it faces).</summary>
        private Vector3? ThrowAim() { return hovered != null ? hovered.Position : hoverOnGround ? hoverPoint : (Vector3?)null; }

        /// <summary>The way a throw from 'unit' would go now: toward the cursor, else its facing.</summary>
        private Vector3 ThrowDirection(Unit unit)
        {
            Vector3? at = ThrowAim();
            if (at.HasValue)
            {
                Vector3 d = at.Value - unit.Position; d.y = 0f;
                if (d.sqrMagnitude > 1e-4f) return d.normalized;
            }
            return sim.Grapples.Facing(unit);
        }

        /// <summary>
        /// Combo timing: seconds the target stays stunned after this ability would land (negative = the stun wears off
        /// that long before). Null when the target isn't stunned, the ability isn't offensive, or the timing isn't known
        /// (an order queued behind others starts at an unknown time).
        /// </summary>
        private float? ComboMargin(Unit planned, ActionDefinition def, Unit target)
        {
            if (S.Plan.Count > 0 || target == null || target.Phase != UnitPhase.Stunned || !IsOffensive(def)) return null;
            float landsAt = sim.Now + def.Windup / Mathf.Max(0.01f, planned.EffectiveActionSpeed());
            return target.PhaseEndsAt - landsAt;
        }

        private static bool IsOffensive(ActionDefinition def)
        {
            return def.Damage > 0f && ActionBehaviors.Get(def.BehaviorId).RollsToHit(def);
        }

        /// <summary>What an attack on this unit would look like right now. Mirrors the sim's hit roll; it's a preview, not the roll.</summary>
        private string TargetPreview(Unit planned, ActionDefinition def, Unit target)
        {
            string reason;
            if (!S.CanTarget(planned, def, target, out reason))
                return reason == "out of range"
                    ? (def.IsRanged
                        ? GameText.Format("orders.preview.queue", "{0}: out of range\nClick to queue it: fires once in range while you keep moving (up to {1:0}s)", target.DisplayName, sim.Rules.MaxRangeWait)
                        : GameText.Format("orders.preview.chase", "{0}: out of reach\nClick to chase: walks at them and strikes once in range", target.DisplayName))
                    : target.DisplayName + ": " + reason;
            if (def.Targeting != TargetType.Enemy) return target.DisplayName;

            float exposure = (def.IsRanged && !def.PiercesTerrain) ? sim.Visibility.GetExposure(planned, target, false) : 1f;
            float height = sim.HeightAccuracyBonus(planned, target, def);
            float bonus = height;
            bonus += ActionBehaviors.Get(def.BehaviorId).PreviewAccuracyBonus(def, def == S.Selected && S.SelectedTranscend);
            bonus += target.IncomingAccuracyBonus();
            float hitChance = Mathf.Clamp01(planned.ActionStat(def, ActionStat.Accuracy) * exposure + bonus);
            // Dodge at the moment it lands: none if the target is still stunned then (a combo).
            float? combo = ComboMargin(planned, def, target);
            float dodge = combo.HasValue && combo.Value >= 0f ? 0f : target.UnstunnedDodge();
            string text = GameText.Format("orders.preview.hit", "{0}: {1:0}% to land\nhit {2:0}%  (exposure {3:0}%)  dodge {4:0}%",
                target.DisplayName, hitChance * (1f - dodge) * 100f, hitChance * 100f, exposure * 100f, dodge * 100f);
            if (height > 0f) text += GameText.Format("orders.preview.high_ground", "\nHIGH GROUND: +{0:0}% hit", height * 100f);
            if (combo.HasValue)
                text += combo.Value >= 0f
                    ? GameText.Format("orders.preview.combo", "\nCOMBO: still stunned when it lands ({0:0.00}s to spare), can't dodge", combo.Value)
                    : GameText.Format("orders.preview.no_combo", "\nNo combo: the stun wears off {0:0.00}s before it lands", -combo.Value);
            return text;
        }

        // ------------------------------------------------------------------ hover + ground markers

        // Hold-to-focus: units that were up for orders when Space went down keep focusing (waiting) in short steps while it is held,
        // with playback slowed. Any other unit that comes up meanwhile is asked for orders as usual.
        private readonly HashSet<string> holdUnits = new HashSet<string>();
        private bool holding;
        private bool holdBlocked;   // a hold was cut short by another unit coming up: ignore Space until it is released
        private float holdStartClock, holdRestoreSpeed;

        private PlaybackDirector Dir { get { return Director; } }

        private void UpdateHoldWait()
        {
            if (!GameInput.Orders.Focus.IsPressed()) { if (holding) EndHoldWait(); holdBlocked = false; return; }
            // Another unit came up for orders mid-hold: stop, and wait for Space to be let go and pressed again.
            if (holding && Active && Current != null && !holdUnits.Contains(Current.Id))
            {
                EndHoldWait();
                holdBlocked = true;
                S.Message = GameText.Format("orders.notice.focus_stopped", "Stopped focusing: {0} is ready. Release and hold Space again to keep focusing.", Current.DisplayName);
            }
            if (holdBlocked) return;
            // A charging unit keeps charging for as long as Space is held.
            if (Active && S.Releasing && Current != null)
            {
                if (!holding) StartHoldWait();
                holdUnits.Add(Current.Id);
                sim.SubmitCommand(UnitCommand.ContinueCharge(Current.Id, HoldWaitStep));
                S.Next();
                return;
            }
            bool canWait = Active && S.Mode == Mode.ChooseAction && S.Plan.Count == 0 && Current != null;
            if (canWait && GameInput.Take(GameInput.Orders.Focus))
            {
                holdUnits.Add(Current.Id);
                if (!holding) StartHoldWait();
            }
            if (holding && canWait && holdUnits.Contains(Current.Id))
            {
                sim.SubmitCommand(UnitCommand.Wait(Current.Id, HoldWaitStep));
                S.Next();
            }
        }

        private void StartHoldWait()
        {
            holding = true;
            if (Dir == null) return;
            Dir.SuppressRamps = true;   // held steps play straight on, no easing in and out of each
            holdStartClock = Dir.PlaybackClock;
            holdRestoreSpeed = Dir.playbackSpeed;
            Dir.SetPlaybackSpeed(HoldPlaybackSpeed);
        }

        private void EndHoldWait()
        {
            holding = false;
            holdUnits.Clear();
            if (Dir != null) { Dir.SetPlaybackSpeed(holdRestoreSpeed); Dir.SuppressRamps = false; }
        }

        /// <summary>While Space is held: how long the battle has run since, top-centre.</summary>
        private void DrawHoldTimer()
        {
            if (!holding || Dir == null) return;
            var style = new GUIStyle(GUI.skin.box) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            style.normal.textColor = new Color(1f, 0.9f, 0.5f);
            string text = GameText.Format("orders.preview.focusing", "Focusing (Space)   +{0:0.00}s", Dir.PlaybackClock - holdStartClock);
            GUI.Box(new Rect(UiScale.Width / 2f - 150f, 110f, 300f, 34f), text, style);
        }

        private void Update()
        {
            if (Suspended) { holdDef = null; focusHoldStart = -1f; if (holding) EndHoldWait(); }   // a tutorial popup is up: nothing held builds
            else             UpdateHoldWait();
            markers.Begin();
            sightEnemies = -1;
            moveSeconds = -1f;
            var unit = Current;
            UpdateKeys();
            unit = Current;   // a key may have moved orders on to the next unit
            if (!Suspended) UpdateHold(unit);
            if (!Suspended) UpdateFocusHold(unit);
            UpdatePrediction(unit);
            if (unit != null) UpdateHover();
            if (unit != null && !Suspended) UpdateFreeAim(unit);
            if (unit != null && !Suspended) UpdatePlaceTurn(unit);
            if (unit != null) Highlight(unit, SelectionColor, true);   // the unit being commanded pulses
            if (unit != null) DrawMarkers(unit);
            // The unit glows violet while an ability is held toward a Transcend, and while a Transcended one is aimed.
            if (unit != null && (HoldProgress > 0f || Transcending)) Highlight(unit, TranscendColor, true);
            markers.End();
        }

        // ------------------------------------------------------------------ free aim (hold the left button)

        private float aimHoldStart = -1f;   // real time the left button went down while picking a single target (-1: not held)
        private Vector2 aimHoldScreen;      // where it went down (a quick click lands there)

        /// <summary>Is the ability being aimed one that can be aimed freely (a single target, nothing else to pick)?</summary>
        private bool FreeAimable()
        {
            if (S.Mode != Mode.PickTarget || S.Selected == null || S.Redirecting || S.Releasing || !BattleSimulation.CanFreeAim(S.Selected) || Current == null) return false;
            // And one that would take the order now: affordable (its required status too) and fine with no target yet.
            var u = S.PlannedUnit(Current);
            string why;
            if (S.Plan.Count == 0 && !sim.CanAfford(u, S.Selected, out why, null, S.SelectedTranscend)) return false;
            return ActionBehaviors.Get(S.Selected.BehaviorId).CanStart(sim, u, UnitCommand.UseActionToward(u.Id, S.Selected, u.Position + Vector3.forward), out why);
        }

        /// <summary>
        /// Holding the left button while picking a single target: let go before FreeAimSeconds and it was a click (on the
        /// unit or ground where it went down); keep holding and the ability is ordered toward the cursor (UseActionToward):
        /// it winds up that way and takes the closest target in its cone as it lands.
        /// </summary>
        private void UpdateFreeAim(Unit unit)
        {
            if (aimHoldStart < 0f) return;
            if (!FreeAimable() || !Active) { aimHoldStart = -1f; return; }
            float held = Time.unscaledTime - aimHoldStart;
            if (!GameInput.Orders.Select.IsPressed())
            {
                aimHoldStart = -1f;
                if (held < FreeAimSeconds) HandleWorldClick(unit, aimHoldScreen);
                return;
            }
            if (held < FreeAimSeconds) return;
            aimHoldStart = -1f;
            Vector3 from = S.PlannedPosition(unit);
            Vector3 d = hoverPoint - from; d.y = 0f;
            if (d.sqrMagnitude < 0.04f) { S.Message = GameText.Get("orders.notice.hold_away", "Hold toward a direction away from the unit."); return; }
            Vector3 toward = from + d.normalized * Mathf.Max(1f, sim.ReachNow(unit, S.Selected));
            S.AddOrder(UnitCommand.UseActionToward(unit.Id, S.Selected, toward).Transcended(S.SelectedTranscend), GameText.Format("orders.plan.aimed", "{0} (aimed)", S.Selected.DisplayName), from);
        }

        /// <summary>The free-aim cone toward the cursor, filling as the button is held; the unit it would take now is lit.</summary>
        private void DrawFreeAimCone(Unit unit, Vector3 from)
        {
            Vector3 d = hoverPoint - from; d.y = 0f;
            if (d.sqrMagnitude < 1e-4f) return;
            d.Normalize();
            float range = sim.ReachNow(unit, S.Selected), k = Mathf.Clamp01((Time.unscaledTime - aimHoldStart) / Mathf.Max(0.05f, FreeAimSeconds));
            float half = BattleSimulation.FreeAimCone * 0.5f;
            System.Func<float, float, Vector3> at = (deg, r) => from + Quaternion.Euler(0f, deg, 0f) * d * r;
            var edge = new List<Vector3> { from };
            for (int i = 0; i <= 16; i++) edge.Add(at(-half + i * BattleSimulation.FreeAimCone / 16f, range));
            edge.Add(from);
            var faint = FreeAimColor; faint.a *= 0.45f;
            markers.Polyline(edge.ToArray(), faint, 0.05f);
            var fill = new List<Vector3>();
            for (int i = 0; i <= 16; i++) fill.Add(at(-half + i * BattleSimulation.FreeAimCone / 16f, range * k));
            markers.Polyline(fill.ToArray(), FreeAimColor, 0.08f);
            var t = sim.FreeAimTarget(S.PlannedUnit(unit), S.Selected, from + d * range);
            if (t != null) { markers.Circle(t.Position, t.BodyRadius + 0.3f, ValidTargetColor, 0.08f); Highlight(t, ValidTargetColor); }
        }

        /// <summary>The player is aiming an order (a target, a point, a move): anything but the ability list is up.</summary>
        public bool Aiming { get { return Active && S.Mode != Mode.ChooseAction; } }

        private bool Transcending { get { return Active && (S.Mode == Mode.PickTarget || S.Mode == Mode.PickDestination) && S.Selected != null && S.SelectedTranscend; } }

        // The hovered move's walking time (-1 = none) and where along the route its label goes (refreshed every Update).
        private float moveSeconds = -1f;
        private Vector3 moveLabelAt;

        private void UpdateHover()
        {
            hovered = null;
            hoverOnGround = false;
            RaycastHit hit;
            if (!PickWorld(Current, GameInput.PointerPosition, out hit, out hovered)) return;
            hoverOnGround = hovered == null;
            hoverPoint = Floor(hit);   // the floor under the cursor (the ground under a floating platform, or its top)
            if (AimingPoint)
            {
                hoverPoint = AimPoint(Current, GameInput.PointerPosition, hit, hovered);   // an enemy under the cursor is aimed at, not blocking the preview
                hoverOnGround = true;
            }
            if (S.Mode == Mode.PickDestination) hoverPoint = DestinationPoint(hit);
        }

        /// <summary>
        /// A range ring of 'range' around 'from', drawn at the height of 'at' (the point or unit being aimed at), so it stays
        /// visible on raised or lower ground and shows the real reach there. Range is a 3D distance, so at a different height the
        /// ring is narrower (sqrt(range^2 - height^2)); 'flat' reaches (dashes, destinations) are measured across the ground
        /// and keep their radius. The ring at the unit's own height stays, faint, for reference.
        /// </summary>
        private void RangeRing(Vector3 from, float range, Vector3? at, bool flat, Color color, float width)
        {
            float dy = at.HasValue ? at.Value.y - from.y : 0f;
            if (Mathf.Abs(dy) < 0.1f) { markers.Circle(from, range, color, width, 96); return; }
            float r = flat ? range : Mathf.Sqrt(Mathf.Max(0f, range * range - dy * dy));
            var faint = color; faint.a *= 0.3f;
            markers.Circle(from, range, faint, width * 0.6f, 96);
            markers.Circle(new Vector3(from.x, at.Value.y, from.z), r, color, width, 96);
        }

        // The ability whose button the cursor was last over (set in OnGUI, drawn the next frame) and that frame.
        private ActionDefinition hoverReachDef;
        private int hoverReachFrame = -10;

        /// <summary>Has no aiming stage (used at once on the user, or with no target): its button shows its reach when hovered.</summary>
        private static bool NoAiming(ActionDefinition def) { return def.Targeting == TargetType.Self || def.Targeting == TargetType.None; }

        /// <summary>
        /// While the cursor is on the button of an ability with no aiming stage (NoAiming): its reach from where the unit will
        /// be (its Range, as aiming would show it) and the area around the unit it hits (AreaRadius, when the behavior centres
        /// it on the user).
        /// </summary>
        private void DrawHoveredReach(Unit unit, Vector3 from)
        {
            var def = hoverReachDef;
            if (def == null || Time.frameCount - hoverReachFrame > 1 || !unit.Actions.Contains(def)) return;
            float range = def.BehaviorId == "dash" ? sim.DashReach(S.PlannedUnit(unit)) : sim.ReachNow(unit, def);
            if (range > 0f && def.Shape != AreaShape.Line) RangeRing(from, range, null, false, RangeColor, 0.06f);
            float radius = unit.ActionStat(def, ActionStat.AreaRadius);
            if (radius > 0f && ActionBehaviors.Get(def.BehaviorId).AreaAroundUser(def)) markers.Circle(from, radius, AreaPreviewColor, 0.07f, 96);
        }

        private void DrawMarkers(Unit unit)
        {
            Vector3 from = S.PlannedPosition(unit);
            markers.Circle(unit.Position, unit.BodyRadius + 0.35f, SelectionColor, 0.07f);

            // The plan so far: routes for queued moves and a ring where the unit will end up.
            foreach (var p in S.Plan) if (p.Path != null) markers.Polyline(sim.Terrain.Drape(p.Path), PlanColor);
            if (S.Plan.Count > 0) markers.Circle(from, unit.BodyRadius + 0.2f, PlanColor, 0.05f);
            // Enemies already picked as targets in the plan stay lit.
            foreach (var p in S.Plan)
            {
                var t = p.Command.TargetUnitId != null && p.Command.TargetUnitId != unit.Id ? sim.GetUnit(p.Command.TargetUnitId) : null;
                if (t != null && t.IsAlive) Highlight(t, PlanColor);
            }

            switch (S.Mode)
            {
                case Mode.ChooseAction:
                    DrawHoveredReach(unit, from);   // only for an ability with no aiming, while its button is hovered: the rest show once picked
                    break;

                case Mode.PickTarget:
                {
                    if (aimHoldStart >= 0f) { DrawFreeAimCone(unit, from); break; }   // holding to aim freely: the cone, filling
                    Color aim = S.SelectedTranscend ? TranscendColor : SelectionColor;
                    if (S.Selected.BehaviorId == "dash")
                    {
                        // Dash: its reach, and where it would land from where the unit will be.
                        var dasher = S.PlannedUnit(unit);
                        Vector3? dashAt = hoverOnGround ? hoverPoint : (Vector3?)null;
                        if (S.SelectedTranscend) RangeRing(from, sim.DashReach(dasher), dashAt, true, RangeColor, 0.03f);   // the plain reach, for comparison
                        RangeRing(from, sim.DashReach(dasher, S.SelectedTranscend), dashAt, true, S.SelectedTranscend ? TranscendColor : RangeColor, 0.05f);
                        if (hoverOnGround)
                        {
                            Vector3 to = sim.DashDestination(dasher, hoverPoint, S.SelectedTranscend);
                            markers.Segment(from, to, aim, 0.08f);
                            markers.Circle(to, unit.BodyRadius, aim, 0.05f);
                        }
                        break;
                    }
                    if (S.Redirecting) { DrawRedirectMarkers(unit); break; }
                    // Reach is measured in 3D, so the ring follows the height of whatever is being aimed at (see RangeRing).
                    Vector3? aimedAt = S.Selected.Targeting == TargetType.Position ? (hoverOnGround ? hoverPoint : (Vector3?)null) : hovered != null ? hovered.Position : hoverOnGround ? hoverPoint : (Vector3?)null;
                    if (S.Selected.Shape != AreaShape.Line) RangeRing(from, sim.ReachNow(unit, S.Selected), aimedAt, false, S.SelectedTranscend ? TranscendColor : RangeColor, 0.06f);
                    if (S.Selected.Targeting == TargetType.Position)
                    {
                        DrawGatherRing(unit, from);
                        if (hoverOnGround) DrawAreaPreview(unit, from);
                        break;
                    }
                    var planned = S.PlannedUnit(unit);
                    foreach (var other in sim.State.Units)
                    {
                        if (!other.IsAlive) continue;
                        if (S.Selected.Targeting == TargetType.Enemy && other.Team == unit.Team) continue;
                        if (S.Selected.Targeting == TargetType.Ally && !BattleSimulation.AllyTargetable(unit, other)) continue;
                        if (S.Selected.CannotTargetSelf && other.Id == unit.Id) continue;
                        string reason;
                        bool ok = S.CanTarget(planned, S.Selected, other, out reason);
                        bool hold = !ok && reason == "out of range";
                        bool isHovered = hovered != null && hovered.Id == other.Id;
                        markers.Circle(other.Position, other.BodyRadius + 0.3f, ok ? ValidTargetColor : hold ? HoldColor : InvalidTargetColor, isHovered ? 0.12f : 0.05f);
                        if (isHovered && hold) markers.Segment(from, other.Position, HoldColor, 0.03f);
                        float? combo = ok ? ComboMargin(planned, S.Selected, other) : null;
                        if (combo.HasValue && combo.Value >= 0f) markers.Circle(other.Position, other.BodyRadius + 0.55f, ComboColor, 0.08f);
                        bool isCombo = combo.HasValue && combo.Value >= 0f;
                        // The unit under the cursor lights up in its verdict's colour (and pulses); combo targets stand out, even behind cover.
                        if (isHovered) Highlight(other, ok ? (isCombo ? ComboColor : ValidTargetColor) : hold ? HoldColor : InvalidTargetColor, true);
                        else if (isCombo) Highlight(other, ComboColor);
                        if (isHovered && ok) markers.Segment(from, other.Position, ValidTargetColor, 0.04f);
                    }
                    break;
                }

                case Mode.PickDestination:
                {
                    // Where the picked unit would be sent: the ring it can go within, and the spot under the cursor.
                    var who = S.DestinationFor;
                    if (who == null) break;
                    Color aim = S.SelectedTranscend ? TranscendColor : SelectionColor;
                    if (S.PickingSecond)
                    {
                        // The first unit is picked: the ability's reach again, and a line to whoever is under the cursor.
                        RangeRing(from, sim.ReachNow(unit, S.Selected), hovered != null ? hovered.Position : (Vector3?)null, false, RangeColor, 0.06f);
                        markers.Circle(who.Position, who.BodyRadius + 0.3f, ValidTargetColor, 0.1f);
                        Highlight(who, ValidTargetColor, true);
                        if (hovered != null && hovered.Id != who.Id)
                        {
                            markers.Segment(who.Position, hovered.Position, aim, 0.06f);
                            markers.Circle(hovered.Position, hovered.BodyRadius + 0.3f, aim, 0.1f);
                        }
                        break;
                    }
                    RangeRing(who.Position, S.Selected.DestinationRange, hoverOnGround ? hoverPoint : (Vector3?)null, true, RangeColor, 0.05f);
                    markers.Circle(who.Position, who.BodyRadius + 0.3f, ValidTargetColor, 0.1f);
                    Highlight(who, ValidTargetColor, true);
                    if (!hoverOnGround) break;
                    bool ok = OrderInputState.FlatDistance(who.Position, hoverPoint) <= S.Selected.DestinationRange;
                    markers.Segment(who.Position, hoverPoint, ok ? aim : InvalidTargetColor, 0.06f);
                    markers.Circle(hoverPoint, who.BodyRadius, ok ? aim : InvalidTargetColor, 0.06f);
                    break;
                }

                case Mode.Grapple:
                {
                    // The held unit, and where the throw would send it.
                    var held = unit.Grapple != null ? sim.GetUnit(unit.Grapple.TargetId) : null;
                    if (held == null) break;
                    Highlight(held, InvalidTargetColor, true);
                    // It swings round to the side it is thrown toward (the cursor), then flies Grapples.ThrowDistance that way.
                    Vector3 dir = ThrowDirection(unit);
                    Vector3 throwFrom = unit.Position + dir * GrappleSystem.CarryOffset(unit, held);
                    Vector3 throwTo = sim.Paths.ClampDash(throwFrom, throwFrom + dir * sim.Grapples.ThrowReach(unit));
                    markers.Segment(throwFrom, throwTo, InvalidTargetColor, 0.06f);
                    markers.Circle(throwTo, held.BodyRadius, InvalidTargetColor, 0.05f);
                    break;
                }

                case Mode.PickMove:
                    if (hoverOnGround && sim.PlanPath(unit, from, sim.FreeSpotNear(unit, hoverPoint, from, true), pathScratch))
                    {
                        Vector3 dest = pathScratch[pathScratch.Count - 1];
                        markers.Polyline(sim.Terrain.Drape(pathScratch), SelectionColor);   // rises and drops where it jumps
                        markers.Circle(dest, 0.35f, SelectionColor, 0.05f);
                        moveSeconds = sim.MoveSeconds(unit, pathScratch);
                        moveLabelAt = Midway(pathScratch);
                        DrawSightFrom(unit, dest);
                    }
                    break;

                case Mode.PickDash:
                {
                    float dist = unit.DashDistanceNow();
                    markers.Circle(unit.Position, dist, RangeColor, 0.03f, 64);
                    if (hoverOnGround)
                    {
                        Vector3 to = sim.DashDestination(unit, hoverPoint);
                        markers.Segment(unit.Position, to, SelectionColor, 0.08f);
                        markers.Circle(to, unit.BodyRadius, SelectionColor, 0.05f);
                    }
                    var attacker = sim.GetUnit(S.Pending[0].AttackerId);
                    if (attacker != null) markers.Circle(attacker.Position, attacker.BodyRadius + 0.3f, InvalidTargetColor, 0.08f);
                    break;
                }
            }
        }

        /// <summary>The point halfway along a path (by ground distance), on the terrain.</summary>
        private Vector3 Midway(List<Vector3> path)
        {
            float total = 0f;
            for (int i = 1; i < path.Count; i++) total += Vector3.Distance(path[i - 1], path[i]);
            float half = total / 2f;
            for (int i = 1; i < path.Count; i++)
            {
                float leg = Vector3.Distance(path[i - 1], path[i]);
                if (leg >= half) return sim.Terrain.OnGround(Vector3.Lerp(path[i - 1], path[i], leg > 1e-4f ? half / leg : 0f));
                half -= leg;
            }
            return path[path.Count - 1];
        }

        /// <summary>Picking a move: the walking time, over the middle of the route (and when the unit is free again).</summary>
        private void DrawMoveLabel()
        {
            var cam = Cam;
            Vector2 at;
            if (moveSeconds < 0f || cam == null || !UiScale.WorldToGui(cam, moveLabelAt + Vector3.up * 0.6f, out at)) return;
            string text = GameText.Format("orders.preview.walk", "{0:0.00}s walk", moveSeconds);
            var style = new GUIStyle(GUI.skin.box) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            style.normal.textColor = SelectionColor;
            float w = style.CalcSize(new GUIContent(text)).x + 12f;
            GUI.Box(new Rect(at.x - w / 2f, at.y - 12f, w, 24f), text, style);
        }

        // Units in sight of the hovered move destination, counted for the cursor label (refreshed every Update).
        private int sightEnemies = -1, sightAllies;

        /// <summary>
        /// Move preview: highlights (through walls too) every unit the mover would have line of sight to standing at 'dest',
        /// with everyone else where they are now. Enemies hidden from the player's side aren't shown.
        /// </summary>
        private void DrawSightFrom(Unit unit, Vector3 dest)
        {
            var mover = unit.Snapshot();   // same Id, so its own body doesn't block
            mover.Position = dest;
            sightEnemies = 0; sightAllies = 0;
            foreach (var other in sim.State.Units)
            {
                if (!other.IsAlive || other.Id == unit.Id || !sim.IsTargetableBy(other, unit)) continue;
                if (!sim.Visibility.HasLineOfSight(mover, other)) continue;
                bool enemy = other.Team != unit.Team;
                if (enemy) sightEnemies++; else sightAllies++;
                Color c = enemy ? SightEnemyColor : SightAllyColor;
                Highlight(other, c);
                markers.Circle(other.Position, other.BodyRadius + 0.3f, c, enemy ? 0.07f : 0.04f);
            }
        }

        /// <summary>Picking a move: how many units are in sight of the hovered destination, next to the cursor.</summary>
        private void DrawSightLabel(Vector2 mouse)
        {
            if (sightEnemies < 0) return;
            string text = GameText.Format("orders.preview.in_sight", "In sight: {0} enem{1}, {2} all{3}", sightEnemies, sightEnemies == 1 ? "y" : "ies", sightAllies, sightAllies == 1 ? "y" : "ies");
            GUI.Box(new Rect(mouse.x + 18f, mouse.y + 4f, 220f, 24f), text);
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>A point 'along' metres down the hovered line, at the line's height there.</summary>
        private Vector3 LinePoint(Vector3 from, Vector3 dir, float along)
        {
            Vector3 p = from + dir * along;
            p.y = S.Selected.IsRanged ? BattleSimulation.LineHeightAt(from, hoverPoint, along) : from.y;   // melee sweeps stay level
            return p;
        }

        /// <summary>Point-targeted preview: the line or circle the action would cover, with the enemies it would catch ringed.</summary>
        /// <summary>Who an ability takes along (Stride In Unison: ActionBehavior.GatherRadius): the ring around the user, and
        /// the allies inside it ringed. Nothing for one that takes no one.</summary>
        private void DrawGatherRing(Unit unit, Vector3 from)
        {
            // Who it takes along (Stride In Unison): the ring around the user, and the allies inside it ringed.
            float gather = ActionBehaviors.Get(S.Selected.BehaviorId).GatherRadius(unit, S.Selected);
            if (gather > 0f)
            {
                markers.Circle(from, gather, GatherColor, 0.05f, 64);
                foreach (var o in sim.State.Units)
                {
                    if (o == unit || !o.IsAlive || o.Team != unit.Team || !sim.IsTargetableBy(o, unit)) continue;
                    Vector3 d = o.Position - from; d.y = 0f;
                    if (d.magnitude <= gather + o.BodyRadius) { markers.Circle(o.Position, o.BodyRadius + 0.3f, GatherColor, 0.07f); Highlight(o, GatherColor); }
                }
            }
        }

        // ------------------------------------------------------------------ turning what is placed (Obstruction's wall: hold R)

        private const float PlaceTurnSpeed = 120f;   // degrees a second while R is held

        /// <summary>Which way the placed shape runs, in degrees: as turned with R, else across the line from 'from' to 'at'.</summary>

        /// <summary>While a rotatable ability is being aimed, holding R turns it (unscaled time: it turns while the battle is paused).</summary>
        private void UpdatePlaceTurn(Unit unit)
        {
            if (S.Mode != Mode.PickTarget || S.Selected == null || !ActionBehaviors.Get(S.Selected.BehaviorId).Rotatable(S.Selected) || !GameInput.Orders.RotateAim.IsPressed()) return;
            S.PlaceYaw = Mathf.Repeat(S.PlaceFacing(S.PlannedPosition(unit), hoverPoint) + PlaceTurnSpeed * Time.unscaledDeltaTime, 360f);
        }

        /// <summary>Obstruction's wall where it would stand: its length across the point, turned as R left it.</summary>
        private void DrawWallPreview(Unit unit, Vector3 from)
        {
            bool inRange = Vector3.Distance(from, hoverPoint) <= sim.ReachNow(unit, S.Selected);
            Color c = inRange ? SelectionColor : InvalidTargetColor;
            var b = ActionBehaviors.Get(S.Selected.BehaviorId);
            float half = b.Param(S.Selected, "length") / 2f, thick = Mathf.Max(0.2f, b.Param(S.Selected, "thickness") / 2f);
            Vector3 dir = WallBehavior.Direction(from, hoverPoint, S.PlaceFacing(from, hoverPoint));
            Vector3 side = new Vector3(-dir.z, 0f, dir.x) * thick;
            Vector3 a = hoverPoint - dir * half, e = hoverPoint + dir * half;
            markers.Polyline(new[] { a + side, e + side, e - side, a - side, a + side }, c, 0.06f);
            markers.Circle(a, 0.35f, c, 0.05f, 16);
            markers.Circle(e, 0.35f, c, 0.05f, 16);
        }

        private void DrawAreaPreview(Unit unit, Vector3 from)
        {
            if (ActionBehaviors.Get(S.Selected.BehaviorId).Rotatable(S.Selected)) { DrawWallPreview(unit, from); return; }
            if (S.Selected.Shape == AreaShape.Cone)
            {
                // A cone from the unit toward the cursor (Repress): its reach is its radius, wherever the cursor is.
                var edge = WorldMarkers.ConeOutline(from, hoverPoint - from, unit.ActionStat(S.Selected, ActionStat.AreaRadius), S.Selected.ConeAngle);
                var loop = new Vector3[edge.Length + 1]; System.Array.Copy(edge, loop, edge.Length); loop[edge.Length] = edge[0];
                markers.Polyline(loop, SelectionColor, 0.06f);
            }
            else if (S.Selected.Shape == AreaShape.Line)
            {
                Vector3 dir = hoverPoint - from; dir.y = 0f;
                if (dir.sqrMagnitude < 1e-4f) return;
                dir.Normalize();
                Vector3 side = Vector3.Cross(Vector3.up, dir) * (S.Selected.LineWidth / 2f);
                // A straight line from the caster through the aimed point (see BattleSimulation.LineHeightAt).
                float aimDist = Mathf.Min(Vector3.Distance(Flat(from), Flat(hoverPoint)), sim.ReachNow(unit, S.Selected));
                Vector3 bend = LinePoint(from, dir, aimDist), end = LinePoint(from, dir, sim.ReachNow(unit, S.Selected));
                markers.Polyline(new[] { from + side, bend + side, end + side, end - side, bend - side, from - side, from + side }, SelectionColor, 0.05f);
                markers.Circle(hoverPoint, 0.3f, SelectionColor, 0.05f, 24);
            }
            else
            {
                bool inRange = Vector3.Distance(from, hoverPoint) <= sim.ReachNow(unit, S.Selected);
                float radius = S.Selected.AreaRadius > 0f ? unit.ActionStat(S.Selected, ActionStat.AreaRadius) : 0.5f;
                markers.Circle(hoverPoint, radius, inRange ? SelectionColor : InvalidTargetColor, 0.06f, 64);
                if (!inRange || S.Selected.Shape != AreaShape.Circle) return;
            }
            var planned = S.PlannedUnit(unit);
            foreach (var hit in sim.UnitsInArea(planned, S.Selected, hoverPoint))
            {
                markers.Circle(hit.Position, hit.BodyRadius + 0.3f, ValidTargetColor, 0.08f);
                float? combo = ComboMargin(planned, S.Selected, hit);
                if (combo.HasValue && combo.Value >= 0f) markers.Circle(hit.Position, hit.BodyRadius + 0.55f, ComboColor, 0.08f);
                if (combo.HasValue && combo.Value >= 0f) Highlight(hit, ComboColor);
            }
        }

        // ------------------------------------------------------------------ panel

        /// <summary>
        /// Orders are on hold (a tutorial popup is waiting to be read): the panel still shows, greyed out, but no click, key or
        /// held key does anything.
        /// </summary>
        public bool Suspended { get; set; }

        private void OnGUI()
        {
            if (UiModal.Open) return;   // a UI Toolkit screen (Controls...) is up over the battle
            var ev = Event.current;
            if (Predicting && ev.isMouse) { if (ev.type == UnityEngine.EventType.MouseUp && ev.button == 1) suppressBack = false; ev.Use(); return; }   // the prediction has the mouse
            if (Suspended && ev.type != UnityEngine.EventType.Repaint && ev.type != UnityEngine.EventType.Layout) return;
            bool wasEnabled = GUI.enabled;
            if (Suspended) GUI.enabled = false;
            try { DrawOrders(); }
            finally { GUI.enabled = wasEnabled; }
        }

        private void DrawOrders()
        {
            GUI.depth = -5;   // in front of the HUD's health and strain bars and the combat text, so the ability popup is never covered
            UiScale.Begin();
            if (UiDeclutter.On) return;   // Alt: only the battle and its bars (release to give orders)
            DrawHoldTimer();
            var unit = Active ? Current : null;
            if (unit == null) { BottomReserved = 0f; return; }
            var e = Event.current;

            DrawTranscendOverlay(unit);   // first: everything else draws over the darkened screen
            DrawMarker(unit);
            if (S.Mode == Mode.PickTarget && S.Selected != null) DrawComboLabels(unit);
            if (S.Mode == Mode.PickMove) DrawMoveLabel();

            // Keys are read in Update (UpdateKeys), from GameInput.Orders.

            var stoppable = new List<Unit>();
            if (S.Mode == Mode.ChooseAction)
            {
                foreach (var other in sim.State.Units)
                    if (other.Team == Team.Player && sim.CanStopOrder(other.Id)) stoppable.Add(other);
            }

            float width = PanelWidth;
            float height = 56f;
            LayoutTiles(unit);
            if (S.Mode == Mode.PickDash) height += 4f;   // header and hint only: the dash is picked in the world
            else if (S.Mode == Mode.ChooseAction) height += ButtonRows(unit) * (ButtonHeight + ButtonGap);
            else height += 34f;
            if (S.Plan.Count > 0) height += 52f;
            if (stoppable.Count > 0) height += 28f;
            panelRect = new Rect((UiScale.Width - width) / 2f, UiScale.Height - height - 4f, width, height);
            BottomReserved = height + 4f;
            GUI.Box(panelRect, GUIContent.none);

            var title = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
            float x = panelRect.x + 10f, y = panelRect.y + 6f;
            GUI.Label(new Rect(x, y, width - 20f, 20f), Header(unit), title);
            y += 20f;
            var hint = new GUIStyle(GUI.skin.label);
            if (!string.IsNullOrEmpty(S.Message)) hint.normal.textColor = new Color(1f, 0.75f, 0.4f);
            GUI.Label(new Rect(x, y, width - 20f, 20f), !string.IsNullOrEmpty(S.Message) ? S.Message : Hint(), hint);
            y += 24f;

            ClearTip();
            tipUnit = unit;   // the popup shows this unit's numbers (upgrades and statuses included)
            bool changed;
            switch (S.Mode)
            {
                case Mode.ChooseAction: changed = DrawChooseAction(unit, x, ref y, stoppable); break;
                case Mode.PickDash: changed = false; break;
                case Mode.Mesmer: changed = DrawMesmer(unit, x, ref y); break;
                case Mode.Grapple: changed = DrawGrapple(unit, x, ref y); break;
                default: changed = DrawPicking(unit, x, ref y); break;
            }
            if (changed || !Active) return;

            // While picking a target, keep the chosen ability's description up so its rules are in view.
            if ((S.Mode == Mode.PickTarget || S.Mode == Mode.PickDestination) && S.Selected != null)
            {
                tipTitle = S.Selected.DisplayName; tipBody = S.Selected.Description; tipStats = null; tipSections = ActionStats(S.Selected, tipUnit); tipWarning = null;
                tipAnchor = new Rect(panelRect.x, panelRect.y, 0f, 0f);
            }
            DrawTip();   // last, so it draws over the panel

            if (S.Mode == Mode.PickTarget) DrawHoverPreview(unit, e.mousePosition);
            if (S.Mode == Mode.PickMove) DrawSightLabel(e.mousePosition);

            if (e.type == UnityEngine.EventType.MouseDown && !panelRect.Contains(e.mousePosition) && !UnitPanel.ScreenRect.Contains(e.mousePosition))
            {
                // A single-target ability: the click waits for the release (a click), or held FreeAimSeconds it is aimed freely.
                if (e.button == 0 && FreeAimable()) { aimHoldStart = Time.unscaledTime; aimHoldScreen = GuiToScreen(e.mousePosition); }
                else if (e.button == 0 && S.Mode != Mode.ChooseAction) HandleWorldClick(unit, GuiToScreen(e.mousePosition));
                if (e.button == 0) e.Use();   // middle and right mouse belong to the camera (pan, rotate)
            }
            // Right-click backs out, but only a click: a right-drag rotates the camera.
            if (e.type == UnityEngine.EventType.MouseUp && e.button == 1 && suppressBack) { suppressBack = false; e.Use(); }   // the end of a prediction's hold
            else if (e.type == UnityEngine.EventType.MouseUp && e.button == 1 && !panelRect.Contains(e.mousePosition) &&
                (Rig == null || !Rig.RightDragged)) { S.Back(); e.Use(); }
        }

        private string Header(Unit unit)
        {
            switch (S.Mode)
            {
                case Mode.PickTarget:
                    if (S.Redirecting)
                        return GameText.Format("orders.popup.redirect", "{0}: {1}, redirect the bullet ({2} left)", unit.DisplayName, S.Selected.DisplayName, sim.RedirectsLeft(unit));
                    if (S.Releasing)
                        return GameText.Format("orders.popup.charging", "{0}: charging {1}  {2:0.00}s ({3:0}%)", unit.DisplayName, S.Selected.DisplayName,
                            unit.ActiveAction != null ? sim.Now - unit.ActiveAction.StartedAt : 0f, sim.ChargeLevel(unit) * 100f);
                {
                    string name = S.SelectedTranscend ? GameText.Format("orders.header.transcended", "TRANSCENDED {0}", S.Selected.DisplayName) : S.Selected.DisplayName;
                    float range = S.Selected.BehaviorId == "dash" ? sim.DashReach(S.PlannedUnit(unit), S.SelectedTranscend) : sim.ReachNow(unit, S.Selected);
                    return S.Selected.Targeting == TargetType.Position
                        ? GameText.Format("orders.header.pick_point", "{0}: click a point for {1} (range {2:0.#}m)", unit.DisplayName, name, range)
                        : GameText.Format("orders.header.pick_target", "{0}: click a target for {1} (range {2:0.#}m)", unit.DisplayName, name, range);
                }
                case Mode.PickMove:
                    if (S.Releasing) return GameText.Format("orders.header.move_charging", "{0}: click the ground to walk there charging ({1:0}% speed)", unit.DisplayName, sim.Rules.ChargeMoveSpeedMultiplier * 100f);
                    return unit.Grapple != null ? GameText.Format("orders.header.move_carrying", "{0}: click the ground to move there, carrying {1}", unit.DisplayName, HeldName(unit))
                                                : GameText.Format("orders.header.move", "{0}: click the ground to move there (lit units: in sight from there)", unit.DisplayName);
                case Mode.PickDestination:
                    if (S.PickingSecond) return GameText.Format("orders.header.pick_second", "{0}: click the unit to swap {1} with ({2})", unit.DisplayName, S.DestinationFor != null ? S.DestinationFor.DisplayName : "it", S.Selected.DisplayName);
                    bool self = S.DestinationFor != null && S.DestinationFor.Id == unit.Id;
                    string named = S.SelectedTranscend ? GameText.Format("orders.header.transcended", "TRANSCENDED {0}", S.Selected.DisplayName) : S.Selected.DisplayName;
                    return self ? GameText.Format("orders.header.pick_destination_self", "{0}: click where you go for {1}", unit.DisplayName, named)
                                : GameText.Format("orders.header.pick_destination", "{0}: click where {1} goes for {2}", unit.DisplayName, S.DestinationFor != null ? S.DestinationFor.DisplayName : "it", named);
                case Mode.Grapple:
                {
                    var g = unit.Grapple;
                    if (g != null && g.AwaitingThrow) return GameText.Format("orders.popup.grab_up", "{0}: the grab is up! Click where to throw {1} (2: toward the cursor, or the way you face)", unit.DisplayName, HeldName(unit));
                    return g == null ? unit.DisplayName : GameText.Format("orders.popup.holding", "{0}: holding {1}!  next headbutt in {2:0.00}s, thrown in {3:0.00}s (click to aim it)", unit.DisplayName, HeldName(unit),
                        Mathf.Max(0f, g.NextHeadbuttAt - sim.Now), Mathf.Max(0f, g.EndsAt - sim.Now));
                }
                case Mode.Mesmer:
                    return GameText.Format("orders.popup.mesmer", "{0}: Mesmerize counter on {1}! {2} strike{3} left", unit.DisplayName,
                        sim.GetUnit(unit.MesmerTargetId) != null ? sim.GetUnit(unit.MesmerTargetId).DisplayName : "?", unit.MesmerStrikesLeft, unit.MesmerStrikesLeft == 1 ? "" : "s");
                case Mode.PickDash:
                {
                    var attacker = sim.GetUnit(S.Pending[0].AttackerId);
                    return GameText.Format("orders.popup.dodged", "{0} dodged {1}! Pick where to dash", unit.DisplayName, attacker != null ? attacker.DisplayName : GameText.Get("orders.popup.dodged_unknown", "an attack"));
                }
                default:
                    return GameText.Format("orders.header.orders", "Orders for {0}    HP {1:0}/{2:0}   Strain {3:0}/{4:0}",
                        unit.DisplayName, unit.Health, unit.MaxHealth, unit.Strain, unit.MaxStrain);
            }
        }

        private string Hint()
        {
            switch (S.Mode)
            {
                case Mode.PickDash: return GameText.Get("orders.hint.dodge_dash", "Click a point inside the ring to dash there: out of the attack's reach, or it lands anyway.");
                case Mode.ChooseAction:
                {
                    if (S.Plan.Count > 0) return GameText.Get("orders.hint.waypoints", "Shift-click more waypoints, click without Shift to finish, or Confirm / Enter to send it.");
                    var followup = Current != null ? S.Followup(Current) : null;
                    if (followup != null) return S.FollowupOpen(Current, followup) ? GameText.Format("orders.hint.followup_open", "Press {0}: {1} again, no aiming. Hold Space to focus.", FollowupKeyName(Current, followup), followup.DisplayName)
                                                                  : GameText.Format("orders.hint.followup", "Press {0} again: {1} on the same target. Hold Space to focus.", FollowupKeyName(Current, followup), followup.DisplayName);
                    return GameText.Get("orders.hint.choose", "Keys 1-0, - = [ ] abilities, G dash; hold one to Transcend it. Shift-click moves for waypoints. Hold Space to focus (sheds strain).");
                }
                case Mode.Mesmer: return GameText.Get("orders.hint.mesmer", "Keep striking, or stop and give a normal order. Any other order ends the counter.");
                case Mode.Grapple: return GameText.Get("orders.hint.grapple", "1 keep headbutting, click or 2 throw now (toward the cursor), F move while carrying them.");
                case Mode.PickDestination: return S.PickingSecond ? GameText.Get("orders.hint.pick_second", "Click the second unit. Right-click or Esc to pick another first unit.") : GameText.Get("orders.hint.pick_destination", "Click a point inside the ring. Right-click or Esc to pick another unit.");
                default:
                    return S.Redirecting ? GameText.Get("orders.hint.redirect", "Click an enemy the bullet can see (green) to send it on. Esc or Stop ends it.")
                         : S.Releasing ? GameText.Get("orders.hint.charging", "Hold Space to keep charging (time runs slowly). Click to release it there. F walks on charging (slowed).")
                                     : GameText.Get("orders.hint.pick", "Shift-click to lay waypoints. Right-click or Esc to go back.");
            }
        }

        /// <summary>Returns true if the panel's state changed (order sent or mode switched): stop drawing this frame's stale panel.</summary>
        // The orders panel spans the bottom of the screen; its buttons are tiles sized so one row usually holds them all.
        private const float PanelMaxWidth = 1500f;
        private const float ButtonWidth = 128f;    // the plan's Confirm / Undo / Clear
        private const float TileMinWidth = 112f, TileMaxWidth = 172f;
        private const float ButtonGap = 6f;

        private static float PanelWidth { get { return Mathf.Min(UiScale.Width - 12f, PanelMaxWidth); } }

        /// <summary>GUI height the orders panel takes at the bottom of the screen (0 when hidden), for other overlays to stay clear of.</summary>
        public static float BottomReserved { get; private set; }

        // This frame's tile layout (see LayoutTiles).
        private float tileWidth = TileMinWidth, tileRowOffset;
        private int tilesPerRow = 1, tileCount;

        /// <summary>
        /// Does 'def' go in the top row, with the universal actions (Move, Dash, Focus): the basic attack, the guard in the
        /// Block slot, and abilities the unit has only for now (Unit.TemporaryActions)? The class's own abilities go below.
        /// </summary>
        private static bool InTopRow(Unit unit, ActionDefinition def)
        {
            return def.Id == unit.BasicAttackId || ActionBehaviors.Get(def.BehaviorId).TakesBlockSlot || unit.TemporaryActions.Contains(def.Id);
        }

        /// <summary>The top row's tiles: its slots, then Move (not for a Makina), Dash, Focus / Wait.</summary>
        private static int TopTileCount(Unit unit) { return OrderInputState.Slots(unit).Count(a => InTopRow(unit, a)) + (OrderInputState.DashOf(unit) != null ? 1 : 0) + (unit.IsMakina ? 0 : 1) + 1; }

        /// <summary>The class abilities' tiles (the rows under the top one).</summary>
        private static int ClassTileCount(Unit unit) { return OrderInputState.Slots(unit).Count(a => !InTopRow(unit, a)); }

        /// <summary>The tile index the class abilities start at: the first of the row after the top row's.</summary>
        private int ClassRowStart(Unit unit) { return Mathf.CeilToInt(TopTileCount(unit) / (float)tilesPerRow) * tilesPerRow; }

        /// <summary>Tile width and columns for this unit's buttons: as wide as the longer of the two parts fits (within bounds),
        /// rows centred.</summary>
        private void LayoutTiles(Unit unit)
        {
            float inner = PanelWidth - 20f;
            tileCount = Mathf.Max(TopTileCount(unit), ClassTileCount(unit));
            tileWidth = Mathf.Clamp((inner - ButtonGap * (tileCount - 1)) / tileCount, TileMinWidth, TileMaxWidth);
            tilesPerRow = Mathf.Max(1, Mathf.FloorToInt((inner + ButtonGap) / (tileWidth + ButtonGap)));
            int cols = Mathf.Min(tilesPerRow, tileCount);
            tileRowOffset = (inner - (cols * tileWidth + (cols - 1) * ButtonGap)) / 2f;
        }

        /// <summary>Width of the widest single word (word wrap can't split one).</summary>
        private static float LongestWord(GUIStyle style, string text)
        {
            float w = 0f;
            foreach (var word in text.Split(' ')) w = Mathf.Max(w, style.CalcSize(new GUIContent(word)).x);
            return w;
        }

        private int ButtonRows(Unit unit) { return Mathf.CeilToInt(TopTileCount(unit) / (float)tilesPerRow) + Mathf.CeilToInt(ClassTileCount(unit) / (float)tilesPerRow); }

        private static GUIStyle tileName, tileDetail, tileKey, tileCaption, tileCorner;

        /// <summary>
        /// A tile button: its key in the top-left corner, the name (wrapped, shrunk if need be, never cut off) in the middle and a
        /// small line of costs or cooldown along the bottom. With an icon, the picture takes the middle instead: alone (the top
        /// row), or with the name as a small line under it ('captioned': the class's abilities), its costs then in the top-right
        /// corner. Returns whether it was clicked.
        /// </summary>
        private static bool Tile(Rect rect, string key, string name, string detail, Texture icon = null, bool captioned = false)
        {
            if (tileName == null)
            {
                tileName = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow };
                tileDetail = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontSize = 10, clipping = TextClipping.Overflow };
                tileKey = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperLeft, fontSize = 11, fontStyle = FontStyle.Bold };
                tileCaption = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow };
                tileCorner = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperRight, fontSize = 9, clipping = TextClipping.Overflow };
            }
            bool clicked = GUI.Button(rect, GUIContent.none);
            bool on = GUI.enabled;
            var text = new Color(1f, 1f, 1f, on ? 1f : 0.45f);
            tileName.normal.textColor = text;
            tileKey.normal.textColor = new Color(1f, 0.85f, 0.45f, on ? 1f : 0.45f);
            tileDetail.normal.textColor = new Color(0.75f, 0.85f, 1f, on ? 0.95f : 0.45f);

            if (icon != null)
            {
                // A picture in place of the words: as large as fits (over the name line), its proportions kept. Greyed out
                // with the tile.
                float captionHeight = 0f;
                if (captioned)
                {
                    // The name, one small line along the bottom, shrunk to fit the tile's width.
                    tileCaption.normal.textColor = text;
                    var cap = new GUIContent(name);
                    int csize = 11;
                    tileCaption.fontSize = csize;
                    while (csize > 7 && tileCaption.CalcSize(cap).x > rect.width - 6f) tileCaption.fontSize = --csize;
                    captionHeight = tileCaption.CalcSize(cap).y;
                    GUI.Label(new Rect(rect.x + 3f, rect.yMax - captionHeight - 1f, rect.width - 6f, captionHeight), cap, tileCaption);
                    if (!string.IsNullOrEmpty(detail))
                    {
                        tileCorner.normal.textColor = tileDetail.normal.textColor;
                        GUI.Label(new Rect(rect.x + 30f, rect.y + 2f, rect.width - 34f, 12f), detail, tileCorner);
                    }
                }
                // The key and the costs sit in the corners; the picture, centred, takes the full height between them.
                var area = new Rect(rect.x + 4f, rect.y + 3f, rect.width - 8f, rect.height - 3f - 1f - Mathf.Max(2f, captionHeight));
                var was = GUI.color;
                GUI.color = new Color(was.r, was.g, was.b, was.a * (on ? 1f : 0.4f));
                GUI.DrawTexture(area, icon, ScaleMode.ScaleToFit, true);
                GUI.color = was;
                if (key != null) GUI.Label(new Rect(rect.x + 5f, rect.y + 1f, 40f, 14f), key, tileKey);
                return clicked;
            }
            bool hasDetail = !string.IsNullOrEmpty(detail);
            var nameRect = new Rect(rect.x + 4f, rect.y + (key != null ? 9f : 2f), rect.width - 8f, rect.height - (key != null ? 9f : 2f) - (hasDetail ? 13f : 2f));
            var content = new GUIContent(name);
            int size = 13;
            tileName.fontSize = size;
            while (size > 9 && (tileName.CalcHeight(content, nameRect.width) > nameRect.height + 1f || LongestWord(tileName, name) > nameRect.width))
                tileName.fontSize = --size;
            GUI.Label(nameRect, content, tileName);
            if (key != null) GUI.Label(new Rect(rect.x + 5f, rect.y + 1f, 30f, 14f), key, tileKey);
            if (hasDetail) GUI.Label(new Rect(rect.x + 2f, rect.yMax - 15f, rect.width - 4f, 13f), detail, tileDetail);
            return clicked;
        }

        /// <summary>
        /// One ability button. Abilities that can be Transcended act on release (or Transcend when held, see UpdateHold), so
        /// their press is caught on mouse-down instead of the button's own click; a violet stripe marks them, and a bar
        /// fills along the bottom while one is held. A damaging one has a stripe on the right for its impact (blue light,
        /// red heavy). Returns true if the panel changed.
        /// </summary>
        private bool AbilityButton(Unit unit, ActionDefinition def, Rect rect, string key, ActionDefinition followup)
        {
            bool usable; string why;
            string detail = S.ActionDetail(unit, def, out usable, out why);
            string name = ActionBehaviors.Get(def.BehaviorId).NameFor(unit, def);   // a staged follow-up goes by its stage's name (Scepter Of Tyranny)
            SetActionTip(rect, def, usable ? null : GameText.Format("orders.button.cant_use", "Can't use now: {0}", why));
            if (NoAiming(def) && UiScale.Hovering(rect)) { hoverReachDef = def; hoverReachFrame = Time.frameCount; }
            var e = Event.current;
            if (usable && S.CanTranscendNow(def) && e.type == UnityEngine.EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                BeginHold(def, null);
                e.Use();
            }
            GUI.enabled = usable;
            bool chainStage = OrderInputState.IsChainStage(unit, def);   // an open follow-up in its opener's slot
            bool openFollowup = usable && S.FollowupOpen(unit, def);   // open by itself (Baneful Domain), even with another follow-up up
            bool linkedNow = usable && sim.LinkedOpenFor(unit, def);   // a linked ability (cyan), stage of a chain or not
            if (!linkedNow && (def == followup || chainStage || openFollowup))
            {
                string tag = chainStage || openFollowup ? GameText.Get("orders.button.followup_tag", "follow-up") : GameText.Get("orders.button.again_tag", "again");
                detail = string.IsNullOrEmpty(detail) ? tag : tag + " · " + detail;
                // The follow-up its key would re-cast: a gold frame and tint so it stands out.
                Fill(new Rect(rect.x - 3f, rect.y - 3f, rect.width + 6f, rect.height + 6f), FollowupColor);
                GUI.backgroundColor = FollowupColor;
            }
            else if (linkedNow)
            {
                // A linked ability, open until another ability is used: a cyan frame, apart from the follow-ups' gold.
                string linkedTag = GameText.Get("orders.button.linked_tag", "linked");
                detail = string.IsNullOrEmpty(detail) ? linkedTag : linkedTag + " · " + detail;
                Fill(new Rect(rect.x - 3f, rect.y - 3f, rect.width + 6f, rect.height + 6f), LinkedColor);
                GUI.backgroundColor = LinkedColor;
            }
            if (def == holdDef) GUI.backgroundColor = Color.Lerp(Color.white, TranscendColor, 0.4f + 0.6f * HoldProgress);
            bool top = InTopRow(unit, def) || def.BehaviorId == "dash";
            bool clicked = Tile(rect, key, name, detail, def.Icon, !top);   // a picture if it has one: alone in the top row, over its name below
            GUI.backgroundColor = Color.white;
            GUI.enabled = true;
            // No cooldown pie while a follow-up of it is still there to use (its chain ignores the cooldown).
            bool followupLeft = def == followup || chainStage || openFollowup || ActionBehaviors.Get(def.BehaviorId).IgnoresCooldown(sim, unit, def, null);
            if (!followupLeft) DrawCooldownWipe(unit, def, rect);
            if (unit.ActionStat(def, ActionStat.Damage) > 0f)
            {
                // A damaging ability's impact: a blue (light) or red (heavy) stripe down its right edge.
                var c = def.Impact == ImpactType.Heavy ? HeavyImpactColor : LightImpactColor;
                Fill(new Rect(rect.xMax - 4f, rect.y + 3f, 3f, rect.height - 6f), new Color(c.r, c.g, c.b, usable ? 0.9f : 0.35f));
            }
            if (S.CanTranscendNow(def))
            {
                Fill(new Rect(rect.x + 1f, rect.y + 3f, 3f, rect.height - 6f), new Color(TranscendColor.r, TranscendColor.g, TranscendColor.b, usable ? 0.9f : 0.35f));
                if (def == holdDef && !holdFired) Fill(new Rect(rect.x + 2f, rect.yMax - 5f, (rect.width - 4f) * HoldProgress, 3f), TranscendColor);
                return false;   // pressed through the hold
            }
            if (clicked) { S.PressAbility(unit, def); return true; }   // like its key: an open follow-up repeats on the same target
            return false;
        }

        // ---- the cooldown wipe: a dark pie over an ability's tile, shrinking clockwise from the top as its cooldown runs down

        private const int WipeSteps = 48;
        private static readonly Texture2D[] wipes = new Texture2D[WipeSteps + 1];
        /// <summary>Per unit and ability: the longest time left seen on its cooldown this time round (the full length to draw
        /// against: a cooldown a behavior sets itself, or one an Etching changed, needs no special case).</summary>
        private readonly Dictionary<string, float> cooldownFull = new Dictionary<string, float>();

        /// <summary>The share (0..1) of 'def''s cooldown 'unit' still has to wait; 0 when it is ready.</summary>
        private float CooldownLeft(Unit unit, ActionDefinition def)
        {
            string key = unit.Id + "|" + def.Id;
            float readyAt;
            float left = unit.CooldownReadyAt.TryGetValue(def.Id, out readyAt) ? readyAt - sim.Now : 0f;
            if (left <= 0.001f) { cooldownFull.Remove(key); return 0f; }
            float full;
            if (!cooldownFull.TryGetValue(key, out full) || left > full) full = Mathf.Max(left, unit.ActionStat(def, ActionStat.Cooldown));
            cooldownFull[key] = full;
            return Mathf.Clamp01(left / Mathf.Max(0.01f, full));
        }

        private void DrawCooldownWipe(Unit unit, ActionDefinition def, Rect rect)
        {
            if (Event.current.type != UnityEngine.EventType.Repaint || S.Plan.Count > 0) return;   // a later order's cooldowns aren't known yet
            float left = CooldownLeft(unit, def);
            if (left <= 0f) return;
            int step = Mathf.Clamp(Mathf.CeilToInt(left * WipeSteps), 1, WipeSteps);
            GUI.DrawTexture(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), Wipe(step), ScaleMode.StretchToFill, true);
        }

        /// <summary>A square texture dark over 'step' / WipeSteps of the circle, counted clockwise from the top (so the dark
        /// part shrinks back toward 12 o'clock), clear elsewhere. Made once per step.</summary>
        private static Texture2D Wipe(int step)
        {
            if (wipes[step] != null) return wipes[step];
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            float share = step / (float)WipeSteps;
            var dark = new Color(0f, 0f, 0f, 0.62f); var clear = new Color(0f, 0f, 0f, 0f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - size / 2f, dy = y + 0.5f - size / 2f;   // texture y runs up the screen
                    float turn = Mathf.Atan2(dx, dy) / (Mathf.PI * 2f);            // 0 at the top, growing clockwise
                    if (turn < 0f) turn += 1f;
                    tex.SetPixel(x, y, 1f - turn <= share ? dark : clear);         // the remaining share ends at the top: it empties clockwise
                }
            tex.Apply();
            return wipes[step] = tex;
        }

        private static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        // ------------------------------------------------------------------ Transcend overlay

        private static Texture2D vignette;

        /// <summary>A soft black vignette: clear in the middle, dark at the edges.</summary>
        private static Texture2D Vignette()
        {
            if (vignette != null) return vignette;
            const int n = 128;
            vignette = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.41421f;
                    px[y * n + x] = new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 1f, d)));
                }
            vignette.SetPixels(px);
            vignette.Apply();
            return vignette;
        }

        /// <summary>
        /// Transcend feedback: the screen darkens (a violet-tinted veil plus a vignette) as an ability is held, flashes when
        /// the Transcend takes, and stays dark with a banner while the Transcended ability is being aimed.
        /// </summary>
        private void DrawTranscendOverlay(Unit unit)
        {
            if (Event.current.type != UnityEngine.EventType.Repaint) return;
            float hold = HoldProgress;
            float k = Transcending ? 1f : hold * hold;
            float flash = Mathf.Clamp01((transcendFlashUntil - Time.unscaledTime) / 0.3f);
            if (k <= 0f && flash <= 0f) return;
            var screen = new Rect(0f, 0f, UiScale.Width, UiScale.Height);
            Fill(screen, new Color(0.08f, 0.02f, 0.15f, 0.3f * k));
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.85f * k);
            GUI.DrawTexture(screen, Vignette(), ScaleMode.StretchToFill);
            GUI.color = old;
            if (flash > 0f) Fill(screen, new Color(TranscendColor.r, TranscendColor.g, TranscendColor.b, 0.35f * flash));

            var def = Transcending ? S.Selected : holdDef;
            if (def == null) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            string text = Transcending
                ? GameText.Format("orders.popup.transcended", "TRANSCENDED {0}   (+{1:0} strain)", def.DisplayName.ToUpperInvariant(), S.TranscendStrainNow(def))
                : GameText.Format("orders.popup.transcending", "Transcending {0}...", def != null ? def.DisplayName : "Focus");
            var r = new Rect(0f, 150f, UiScale.Width, 34f);
            style.normal.textColor = new Color(0f, 0f, 0f, 0.8f * Mathf.Max(k, 0.3f));
            GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), text, style);
            style.normal.textColor = new Color(TranscendColor.r, TranscendColor.g, TranscendColor.b, Mathf.Max(k, 0.3f));
            GUI.Label(r, text, style);
        }

        private int topTiles;

        /// <summary>A top-row tile (index below topTiles): each of its rows centred on the tiles it has.</summary>
        private Rect TopRect(int index, float x, float y)
        {
            int row = index / tilesPerRow, col = index % tilesPerRow;
            int inRow = Mathf.Min(tilesPerRow, topTiles - row * tilesPerRow);
            float inner = PanelWidth - 20f;
            float offset = (inner - (inRow * tileWidth + (inRow - 1) * ButtonGap)) / 2f;
            return new Rect(x + offset + col * (tileWidth + ButtonGap), y + row * (ButtonHeight + ButtonGap), tileWidth, ButtonHeight);
        }

        private Rect ButtonRect(int index, float x, float y)
        {
            int row = index / tilesPerRow, col = index % tilesPerRow;
            return new Rect(x + tileRowOffset + col * (tileWidth + ButtonGap), y + row * (ButtonHeight + ButtonGap), tileWidth, ButtonHeight);
        }

        // ------------------------------------------------------------------ ability popup

        /// <summary>The ability popup's sections (AbilityTipView: shared with the campaign screens).</summary>
        private List<TipSection> ActionStats(ActionDefinition def, Unit who = null) { return AbilityTipView.Build(def, who, sim); }

        // Hover tooltip for the button under the mouse, rebuilt every OnGUI event. Abilities fill tipSections; the plain
        // buttons (Move, Focus...) give a line of tipStats instead.
        private string tipTitle, tipBody, tipStats, tipWarning;
        private Unit tipUnit;
        private List<TipSection> tipSections;
        private Rect tipAnchor;

        private void SetTip(Rect button, string title, string body, string stats = null, string warning = null)
        {
            if (!UiScale.Hovering(button)) return;
            tipTitle = title; tipBody = body; tipStats = stats; tipSections = null; tipWarning = warning; tipAnchor = button;
        }

        private void SetActionTip(Rect button, ActionDefinition def, string warning)
        {
            if (!UiScale.Hovering(button)) return;
            SetTip(button, def.DisplayName, string.IsNullOrEmpty(def.Description) ? null : def.Description, null, warning);
            tipSections = ActionStats(def, tipUnit);
        }

        private void ClearTip() { tipTitle = null; }

        /// <summary>Floating box just above the hovered button (or above the panel), kept on screen: drawn by AbilityTipPanel,
        /// the same popup the campaign screens show. A long one widens to fit above the panel; if even the widest is too
        /// tall, it comes down over the panel, and at worst it starts at the top of the screen.</summary>
        private void DrawTip()
        {
            if (string.IsNullOrEmpty(tipTitle)) return;
            var content = new TipContent { Title = tipTitle, Body = tipBody, Stats = tipStats, Warning = tipWarning, Sections = tipSections };
            float above = Mathf.Min(tipAnchor.y, panelRect.y) - 10f;
            float width = AbilityTipPanel.WidthToFit(content, above, Mathf.Min(AbilityTipPanel.MaxWidth, UiScale.Width - 8f));
            float height = AbilityTipPanel.Height(content, width);
            float x = Mathf.Clamp(tipAnchor.x, 4f, UiScale.Width - width - 4f);
            float y = height <= above ? above + 4f - height : Mathf.Max(4f, UiScale.Height - height - 4f);
            AbilityTipPanel.Draw(new Rect(x, y, width, height), content);
        }

        private bool DrawChooseAction(Unit unit, float x, ref float y, List<Unit> stoppable)
        {
            const float bw = ButtonWidth, gap = ButtonGap;
            // The top row: the basic attack and the guard, Move, Dash, Focus, and abilities had only for now; the class's own
            // abilities on the rows below it. Each slot keeps its hotkey whichever row it is in.
            int index = 0, classIndex = ClassRowStart(unit);
            topTiles = TopTileCount(unit);   // the top row's tiles are centred on their own (TopRect)
            var followup = S.Followup(unit);
            var slots = OrderInputState.Slots(unit);
            for (int s = 0; s < slots.Count; s++)
            {
                var def = slots[s];
                if (!InTopRow(unit, def) || def.Id != unit.BasicAttackId) continue;   // the basic attack first
                if (AbilityButton(unit, def, TopRect(index++, x, y), SlotKey(s), followup)) return true;
            }
            for (int s = 0; s < slots.Count; s++)
            {
                var def = slots[s];
                if (InTopRow(unit, def)) continue;
                if (AbilityButton(unit, def, ButtonRect(classIndex++, x, y), SlotKey(s), followup)) return true;
            }
            bool rooted = S.Plan.Count == 0 && unit.IsRooted;
            if (!unit.IsMakina)   // a Makina can't move
            {
                var moveRect = TopRect(index++, x, y);
                SetTip(moveRect, GameText.Get("orders.button.move", "Move"), GameText.Get("orders.button.move_tip", "Walk to any point on the navmesh. Hold Shift to click waypoints to walk through on the way."),
                    GameText.Format("orders.button.move_speed", "speed {0:0.#} m/s", unit.EffectiveMoveSpeed()), rooted ? GameText.Get("orders.notice.immobilized", "Can't move: immobilized") : null);
                GUI.enabled = !rooted;
                if (Tile(moveRect, "F", GameText.Get("orders.button.move", "Move"), rooted ? GameText.Get("orders.button.rooted", "rooted") : GameText.Format("orders.button.move_tile", "{0:0.#} m/s", unit.EffectiveMoveSpeed()), MoveIcon))
                {
                    GUI.enabled = true; S.Mode = Mode.PickMove; S.Message = null; return true;
                }
                GUI.enabled = true;
            }
            var dash = OrderInputState.DashOf(unit);
            if (dash != null && AbilityButton(unit, dash, TopRect(index++, x, y), "G", followup)) return true;
            for (int s = 0; s < slots.Count; s++)   // the guard (Block), then anything had only for now (Overwrite)
            {
                var def = slots[s];
                if (!InTopRow(unit, def) || def.Id == unit.BasicAttackId || !ActionBehaviors.Get(def.BehaviorId).TakesBlockSlot) continue;
                if (AbilityButton(unit, def, TopRect(index++, x, y), SlotKey(s), followup)) return true;
            }
            var waitRect = TopRect(index++, x, y);
            string holdNote = "\n" + GameText.Format("orders.button.focus_hold_tip", "Hold the button for a {0:0}s order instead, which can be stopped from another unit's turn.", LongFocusSeconds);
            if (unit.IsMakina)
                SetTip(waitRect, GameText.Get("orders.button.wait", "Wait"), GameText.Format("orders.button.wait_tip", "Stand still for {0:0.00}s, then ask for orders again. A Makina never enters Clear Mind: its strain only climbs, and it breaks at its maximum.", WaitSeconds) + holdNote,
                    GameText.Format("orders.button.wait_strain", "+{0:0.#} strain/s", unit.StrainDrift), null);
            else
                SetTip(waitRect, GameText.Get("orders.button.focus", "Focus"), GameText.Format("orders.button.focus_tip", "Stand still and focus for {0:0.00}s, then ask for orders again. After {1:0.###}s of focus in a row (back-to-back Focus orders, or hold Space to keep focusing with time running slowly) the unit enters Clear Mind: strain drains fast until it does anything else. A hit restarts the count.",
                    WaitSeconds, sim.FocusDelayOf(unit)) + holdNote, GameText.Format("orders.button.focus_strain", "sheds {0:0} strain/s in Clear Mind", sim.FocusStrainOf(unit)));
            var fe = Event.current;
            if (fe.type == UnityEngine.EventType.MouseDown && fe.button == 0 && waitRect.Contains(fe.mousePosition)) { focusHoldStart = Time.unscaledTime; fe.Use(); }   // acts on release, or a long Focus if held
            if (focusHoldStart >= 0f) GUI.backgroundColor = Color.Lerp(Color.white, TranscendColor, 0.4f + 0.6f * FocusHoldProgress);
            bool focusClicked = Tile(waitRect, "Space", unit.IsMakina ? GameText.Get("orders.button.wait", "Wait") : GameText.Get("orders.button.focus", "Focus"), GameText.Format("orders.button.focus_tile_hold", "{0:0.00}s · hold: {1:0}s", WaitSeconds, LongFocusSeconds), FocusIcon);
            GUI.backgroundColor = Color.white;
            if (focusHoldStart >= 0f) Fill(new Rect(waitRect.x + 2f, waitRect.yMax - 5f, (waitRect.width - 4f) * FocusHoldProgress, 3f), TranscendColor);
            if (focusClicked) { OrderFocus(unit); return true; }
            for (int s = 0; s < slots.Count; s++)
            {
                var def = slots[s];
                if (!InTopRow(unit, def) || def.Id == unit.BasicAttackId || ActionBehaviors.Get(def.BehaviorId).TakesBlockSlot) continue;
                if (AbilityButton(unit, def, TopRect(index++, x, y), SlotKey(s), followup)) return true;
            }
            y += ButtonRows(unit) * (ButtonHeight + gap);

            if (S.Plan.Count > 0)
            {
                string steps = string.Join("   ", S.Plan.Select((p, i) => (i + 1) + ". " + p.Label).ToArray());
                GUI.Label(new Rect(x, y, panelRect.width - 20f, 20f), GameText.Format("orders.plan.row", "Plan: {0}", steps));
                y += 20f;
                if (GUI.Button(new Rect(x, y, bw, 24f), GameText.Get("orders.plan.confirm", "Confirm (Enter)"))) { S.ConfirmPlan(); return true; }
                if (GUI.Button(new Rect(x + bw + gap, y, bw, 24f), GameText.Get("orders.plan.undo", "Undo (Bksp)"))) { S.Plan.RemoveAt(S.Plan.Count - 1); return true; }
                if (GUI.Button(new Rect(x + 2f * (bw + gap), y, bw, 24f), GameText.Get("orders.plan.clear", "Clear"))) { S.Plan.Clear(); return true; }
                y += 24f + gap;
            }

            // Walks and held Focuses in progress can be cut short while it's a friendly unit's turn, for free.
            float sx = x;
            foreach (var other in stoppable)
            {
                if (!sim.CanStopOrder(other.Id)) continue;
                if (GUI.Button(new Rect(sx, y, 180f, 22f), GameText.Format("orders.button.stop_other", "Stop {0}", other.DisplayName)))
                {
                    sim.StopOrder(other.Id);
                    S.Message = GameText.Format("orders.notice.stopped_other", "{0} stopped; it will ask for orders next.", other.DisplayName);
                    return true;
                }
                sx += 186f;
            }
            return false;
        }

        /// <summary>Mesmerize counter: another rapid strike at the attacker, or stop and give a normal order.</summary>
        private bool DrawMesmer(Unit unit, float x, ref float y)
        {
            var old = GUI.backgroundColor;
            GUI.backgroundColor = FollowupColor;
            bool strike = GUI.Button(new Rect(x, y, 220f, 28f), GameText.Format("orders.popup.mesmer_strike", "1  Strike ({0} left)", unit.MesmerStrikesLeft));
            GUI.backgroundColor = old;
            bool stop = GUI.Button(new Rect(x + 230f, y, 160f, 28f), GameText.Get("orders.popup.mesmer_stop", "2  Stop"));
            y += 34f;
            if (strike) { S.MesmerStrike(unit); return true; }
            if (stop) { S.MesmerStop(unit); return true; }
            return false;
        }

        private string HeldName(Unit unit)
        {
            var held = unit.Grapple != null ? sim.GetUnit(unit.Grapple.TargetId) : null;
            return held != null ? held.DisplayName : "?";
        }

        /// <summary>Holding someone (Subjugate): keep headbutting, throw now, or move while carrying them.</summary>
        private bool DrawGrapple(Unit unit, float x, ref float y)
        {
            var holdRect = new Rect(x, y, 220f, 28f);
            var throwRect = new Rect(x + 230f, y, 170f, 28f);
            var moveRect = new Rect(x + 410f, y, 200f, 28f);
            bool headbutts = sim.Grapples.HoldHeadbutts(unit);   // Subjugate headbutts; Grasp and Impel just holds
            SetTip(holdRect, headbutts ? GameText.Get("orders.popup.grapple_headbutt", "Keep headbutting") : GameText.Get("orders.popup.grapple_hold", "Keep holding"),
                headbutts ? GameText.Get("orders.popup.grapple_headbutt_tip", "Stand and keep hold: headbutt again, then choose again.") : GameText.Get("orders.popup.grapple_hold_tip", "Stand and keep hold a moment, then choose again."));
            bool awaiting = sim.Grapples.AwaitingThrow(unit);
            SetTip(throwRect, GameText.Get("orders.popup.grapple_throw", "Throw now"), GameText.Get("orders.popup.grapple_throw_tip", "Wind up the throw and hurl them toward the cursor (or click the ground to throw that way)."));
            SetTip(moveRect, GameText.Get("orders.button.move", "Move"), headbutts ? GameText.Get("orders.popup.grapple_move_headbutt_tip", "Walk somewhere, carrying them. You keep headbutting on the way.") : GameText.Get("orders.popup.grapple_move_tip", "Walk somewhere, carrying them."));
            var old = GUI.backgroundColor;
            GUI.backgroundColor = FollowupColor;
            GUI.enabled = !awaiting;   // the grab is up: throwing is all that's left
            bool hold = GUI.Button(holdRect, "1  " + (headbutts ? GameText.Get("orders.popup.grapple_headbutt", "Keep headbutting") : GameText.Get("orders.popup.grapple_hold", "Keep holding")));
            GUI.backgroundColor = old;
            GUI.enabled = true;
            var throwDef = sim.Grapples.ThrowActionOf(unit);   // a throw of its own (Impel) goes by its name
            bool toss = GUI.Button(throwRect, "2  " + (throwDef != null && unit.Grapple != null && throwDef != unit.Grapple.Definition ? throwDef.DisplayName : GameText.Get("orders.popup.grapple_throw_button", "Throw")));
            GUI.enabled = !awaiting;
            bool move = GUI.Button(moveRect, GameText.Get("orders.popup.grapple_move", "F  Move (carrying)"));
            GUI.enabled = true;
            y += 34f;
            if (hold) { S.GrappleHold(unit); return true; }
            if (toss) { S.GrappleThrow(unit, ThrowAim()); return true; }
            if (move) { S.Mode = Mode.PickMove; S.Message = null; return true; }
            return false;
        }

        private bool DrawPicking(Unit unit, float x, ref float y)
        {
            if (S.Redirecting) { if (GUI.Button(new Rect(x, y, 120f, 28f), GameText.Get("orders.popup.redirect_stop", "Stop (Esc)"))) { S.StopRedirect(); return true; } }
            else if (S.Releasing) GUI.Label(new Rect(x, y, panelRect.width - 20f, 28f), GameText.Get("orders.popup.charge_note", "Can't be cancelled. Any damage breaks the charge. F: walk on charging."));
            else if (GUI.Button(new Rect(x, y, 100f, 28f), GameText.Get("orders.button.back", "Back"))) { S.Back(); return true; }
            y += 34f;
            if (S.Plan.Count > 0)
                GUI.Label(new Rect(x, y, panelRect.width - 20f, 20f),
                    GameText.Format("orders.plan.row", "Plan: {0}", string.Join("   ", S.Plan.Select((p, i) => (i + 1) + ". " + p.Label).ToArray())));
            return false;
        }


        private void DrawHoverPreview(Unit unit, Vector2 mouse)
        {
            if (S.Selected == null || S.Selected.Targeting == TargetType.Position || hovered == null) return;
            string preview = TargetPreview(S.PlannedUnit(unit), S.Selected, hovered);
            int lines = preview.Split('\n').Length;
            GUI.Box(new Rect(mouse.x + 18f, mouse.y + 4f, 330f, 8f + lines * 17f), preview);
        }

        /// <summary>"COMBO" over every target this ability would still catch stunned (dodge 0) when it lands.</summary>
        private void DrawComboLabels(Unit unit)
        {
            var cam = Cam;
            if (cam == null || Context == null || Context.Registry == null || !IsOffensive(S.Selected)) return;
            var planned = S.PlannedUnit(unit);
            IEnumerable<Unit> candidates = S.Selected.Targeting == TargetType.Position
                ? (hoverOnGround ? sim.UnitsInArea(planned, S.Selected, hoverPoint) : Enumerable.Empty<Unit>())
                : sim.State.Units.Where(o => o.IsAlive && Pickable(unit, o));
            var style = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            foreach (var other in candidates)
            {
                string reason;
                if (S.Selected.Targeting != TargetType.Position && !S.CanTarget(planned, S.Selected, other, out reason)) continue;
                float? combo = ComboMargin(planned, S.Selected, other);
                UnitView view;
                if (!combo.HasValue || combo.Value < 0f || !Context.Registry.TryGetValue(other.Id, out view)) continue;
                Vector2 at;
                if (!UiScale.WorldToGui(cam, view.transform.position + Vector3.up * 2.6f, out at)) continue;
                var r = new Rect(at.x - 50f, at.y - 12f, 100f, 24f);
                style.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
                GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), GameText.Get("orders.preview.combo_tag", "COMBO"), style);
                style.normal.textColor = ComboColor;
                GUI.Label(r, GameText.Get("orders.preview.combo_tag", "COMBO"), style);
            }
        }

        private void DrawMarker(Unit unit)
        {
            var cam = Cam;
            UnitView view;
            if (cam == null || Context == null || Context.Registry == null || !Context.Registry.TryGetValue(unit.Id, out view)) return;
            Vector2 at;
            if (!UiScale.WorldToGui(cam, view.transform.position + Vector3.up * 3f, out at)) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            style.normal.textColor = SelectionColor;
            GUI.Label(new Rect(at.x - 20f, at.y - 20f, 40f, 40f), "▼", style);
        }
    }
}
