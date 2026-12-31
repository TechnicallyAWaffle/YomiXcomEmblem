using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using InputAction = UnityEngine.InputSystem.InputAction;
using UIDocument = UnityEngine.UIElements.UIDocument;
using Mode = TacticsGame.Presentation.OrderMode;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The order panel (drawn in UI Toolkit by OrdersView from the OrdersFrame this fills each LateUpdate; keys and clicks are
    /// read in Update). While the world is held, it walks the pending decisions one unit at a time:
    ///   Action decision: pick an action (then click a target / point), Move (click the ground), Dash, Focus (a wait that sheds strain) or Auto.
    ///                    Unit targets must be in line of sight from where the unit will be; aiming a move highlights
    ///                    the units in sight from the destination.
    ///                    Planning Mode (the Queue key, Shift by default, toggles it; the screen's edges darken): orders queue
    ///                    up behind each other, each given from where the ones before leave the unit, and a see-through ghost
    ///                    of the unit acts the plan out in real time (PlanGhost). Back-to-back moves are one walk through
    ///                    each point. The Queue key again, or Confirm, sends the plan; Esc leaves without sending it.
    ///                    Tab goes through every squad unit, whatever it is doing; the camera pans to it. One with a plan
    ///                    under way can have it stopped (the queue goes; a walk or Focus ends at once); one mid-action with
    ///                    nothing queued is only looked at. While the battle plays on, Tab only pans the camera.
    ///   Dodge dash:      click any point inside the dash ring (or a compass button for a full-range dash).
    /// Keys: 1-0 abilities, F move (hold: Transcended), G dash, hold Space focus, Shift Planning Mode, Enter send the plan, Backspace undo, Z re-center, Esc / right-click back
    /// (a right-drag rotates the camera instead). The camera glides to each unit as it comes up for orders. Ground markers show the unit, its plan, ranges and targets.
    /// Transcend: holding an ability that can be Transcended (its key or its button) for TranscendHoldSeconds picks its
    /// Transcended version (extra strain) instead; a quick press is the normal one. The screen darkens as the hold builds
    /// and stays dark while the Transcended ability is aimed.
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
            inspector = s.Inspector;
            hud = s.Hud;
            vfx = s.Vfx;
        }

        public BattleContext Context;
        public Camera Camera;
        public float WaitSeconds = 0.5f;
        public float RaycastDistance = 500f;
        [Tooltip("The tactical camera rig; found automatically if left empty.")]
        public TacticsCamera CameraRig;
        [Tooltip("Center the camera on each unit (and reset its rotation) when it is ready for orders.")]
        public bool FocusOnReadyUnit = true;

        [Header("Planning Mode")]
        [Tooltip("How dark the screen's edges get while in Planning Mode (0..1).")]
        [Range(0f, 1f)] public float PlanningEdgeDark = 0.35f;
        [Tooltip("Real seconds the edges take to darken (or clear) as Planning Mode starts (or ends).")]
        [Min(0.01f)] public float PlanningFadeSeconds = 0.2f;
        [Tooltip("How far the battle's colours fade to grey in Planning Mode (0..1); the unit and its ghost stay as they are.")]
        [Range(0f, 1f)] public float PlanningFade = 0.55f;

        private BattleHUD hud;
        private CombatVfx vfx;
        private PlanGhost ghost;
        private float planningDim;
        private readonly SceneDim planningFade = new SceneDim();
        private UnitView fadeSparesUnit, fadeSparesGhost;   // what planningFade leaves unfaded now
        private PlanPreview trailOf;                          // the preview 'trail' was read from
        private PlanTrail trail;
        private readonly List<BattleHUD.HudTag> planTags = new List<BattleHUD.HudTag>();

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
        [Min(32f)] public float ButtonHeight = 48f;

        [Header("Markers")]
        public Color SelectionColor = new Color(1f, 0.9f, 0.3f, 0.9f);
        [Tooltip("Seconds the left button is held while picking a target before the ability is aimed freely that way instead.")]
        public float FreeAimSeconds = 1f;
        public Color FreeAimColor = new Color(1f, 0.75f, 0.35f, 0.9f);   // the free-aim cone while it fills
        public Color GatherColor = new Color(0.55f, 0.85f, 1f, 0.85f);   // who an ability takes along (Stride In Unison)
        public Color RangeColor = new Color(1f, 1f, 1f, 0.35f);
        [Tooltip("The reach of the ability whose button is hovered: its ring.")]
        public Color HoveredReachColor = new Color(0.2f, 0.62f, 1f, 0.95f);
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
        [Tooltip("Holding the Focus button (with the mouse, as long as a Transcend) orders a Focus until the unit's strain is gone, " +
                 "or this long if it has none. It can be stopped early from another unit's turn.")]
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
        // Move held toward a Transcended walk (Transcend Move, Void Move): since when (below 0: not held), on which key (null: the mouse).
        private float moveHoldStart = -1f;
        private InputAction moveHoldKey;
        private WorldMarkers markers;
        private Unit hovered;
        private bool hoverOnGround;
        private Vector3 hoverPoint;

        private bool Active { get { return S.Active; } }
        private Camera Cam { get { return Camera != null ? Camera : Camera.main; } }
        private Unit Current { get { return S.Current; } }

        private void Awake()
        {
            S.Began += () => { holdDef = null; if (FocusOnReadyUnit) FocusCurrent(); };
            S.Looked += u => { if (u != null && Rig != null) Rig.FocusOn(u.Position, false, true); };
            S.OrderFailed += why => { if (hud != null) hud.Alert(why); };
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

        public override bool TryAnswerAll(BattleSimulation sim, IReadOnlyList<DecisionRequest> requests) { return S.TryAnswerAll(sim, requests); }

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
            if (!Active && !Suspended && GameInput.Take(GameInput.Orders.CycleUnit)) { LookAtNextSquadUnit(); return; }
            if (Suspended || UiDeclutter.On || !Active) return;
            var unit = Current;
            if (unit == null) return;
            var keys = GameInput.Orders;
            if (GameInput.Take(keys.CycleUnit)) { S.CycleNext(); return; }
            if (GameInput.Take(keys.Back)) { S.Back(); return; }
            if (S.ViewingUnit != null) return;   // a unit on its way looked at (Tab): only its button, Tab and Back
            if (GameInput.Take(keys.Queue)) { S.TogglePlanning(); return; }   // Planning Mode on, or off (sending the plan)
            if ((S.Mode == Mode.ChooseAction || S.Mode == Mode.PickMove) && S.Plan.Count > 0 && GameInput.Take(keys.Confirm)) { S.ConfirmPlan(); return; }
            foreach (var key in Hotkeys())
                if (GameInput.Take(key) && HandleHotkey(unit, key)) return;
        }

        private int lookIndex = -1;

        /// <summary>While the battle plays on (nobody giving orders): Tab pans the camera to the next squad unit, where its
        /// view stands now (the battle itself may already be further on). Not in a replay.</summary>
        private void LookAtNextSquadUnit()
        {
            if (sim == null || Director == null || Rig == null || Director.IsReplay) return;
            var views = sim.State.Units.Where(u => u != null && u.IsAlive && u.PlayerOrdered)
                                       .Select(u => Director.FindView(u.Id)).Where(v => v != null && !v.IsDead).ToList();
            if (views.Count == 0) return;
            lookIndex = (lookIndex + 1) % views.Count;
            Rig.FocusOn(views[lookIndex].transform.position, false, true);
        }

        /// <summary>The order hotkeys, in the order they are checked: re-center, move, undo, dash, block, then the ability slots.</summary>
        private static IEnumerable<InputAction> Hotkeys()
        {
            var keys = GameInput.Orders;
            yield return keys.Recenter; yield return keys.Move; yield return keys.Undo; yield return keys.Dash; yield return keys.Block;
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
                if (key == keys.Move && S.Mode != Mode.PickMove && S.CantMove(unit) == null && !unit.IsMakina) { S.Mode = Mode.PickMove; S.Message = null; return true; }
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
            if (slot >= 0 || key == keys.Dash || key == keys.Block)
            {
                var def = key == keys.Dash ? OrderInputState.DashOf(unit) : key == keys.Block ? OrderInputState.GuardOf(unit)
                          : slot < slots.Count ? slots[slot] : null;
                if (def == null) return slot >= 0;
                if (Access(unit, def.Id) != TileAccess.Shown) return true;   // not on the panel yet: its key does nothing
                if (holdDef == def && holdKey == key) return true;   // the key repeating while it is held
                bool usable; string why;
                S.ActionDetail(unit, def, out usable, out why);
                if (!usable) { S.Message = GameText.Format("orders.notice.cant_use", "{0}: can't use now ({1})", def.DisplayName, ReasonText.Of(why)); return true; }
                if (S.CanTranscendNow(def)) { BeginHold(def, key); return true; }   // acts on release, or Transcends if held
                S.PressAbility(unit, def);
                return true;
            }
            if (key == keys.Move)
            {
                    if (Access(unit, MoveTile) != TileAccess.Shown) return true;
                    if (unit.IsMakina) { S.Message = GameText.Get("orders.notice.makina_cant_move", "A Makina can't move."); return true; }
                    string cantMove = S.CantMove(unit);
                    if (cantMove != null) { S.Message = cantMove; return true; }
                    if (moveHoldStart >= 0f) return true;   // the key repeating while it is held
                    if (TranscendedMoveSystem.Has(unit)) { moveHoldStart = Time.unscaledTime; moveHoldKey = key; return true; }   // walks on release, Transcended if held
                    S.ChooseMove(unit);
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
        private float MoveHoldProgress { get { return moveHoldStart >= 0f ? Mathf.Clamp01((Time.unscaledTime - moveHoldStart) / Mathf.Max(0.05f, TranscendHoldSeconds)) : -1f; } }

        /// <summary>Every frame while Move is held: held long enough, the walk to pick is Transcended; let go before, a plain one.</summary>
        private void UpdateMoveHold(Unit unit)
        {
            if (moveHoldStart < 0f) return;
            bool down = moveHoldKey != null ? moveHoldKey.IsPressed() : GameInput.Orders.Select.IsPressed();
            bool full = MoveHoldProgress >= 1f;
            if (!full && down) return;
            moveHoldStart = -1f;
            if (unit == null) return;
            S.ChooseMove(unit, full);
            if (S.MoveTranscend) transcendFlashUntil = Time.unscaledTime + 0.4f;
        }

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
        private EnemyInspector inspector;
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

        // ------------------------------------------------------------------ what the aimed ability would do (on the bars)

        [Header("Forecast (while aiming)")]
        [Tooltip("Real seconds the aim must rest on the same units before what it would do to them shows on their bars.")]
        [Min(0f)] public float ForecastDelay = 0.08f;
        private string forecastKey, forecastDone;
        private float forecastKeySince;

        /// <summary>
        /// Every frame: what the order the cursor would give does to each unit it touches (BattleSimulation.Forecast), for their
        /// bars (BattleHUD.ShowForecast) and weakpoints (CombatVfx.Forecast). Worked out once for each set of units aimed at:
        /// it plays the battle out in a fork.
        /// </summary>
        private void UpdateForecast(Unit unit)
        {
            if (hud != null) hud.AimedExecute = unit != null && Active && S.Mode == Mode.PickTarget && S.Selected != null ? ActionBehaviors.Get(S.Selected.BehaviorId).ExecutesBelow(unit, S.Selected) : 0f;
            string key = null;
            var order = unit != null && Active && !Suspended && !Predicting && !UiDeclutter.On && aimHoldStart < 0f ? ForecastOrder(unit, out key) : null;
            if (order == null || key != forecastKey)
            {
                forecastKey = order != null ? key : null;
                forecastKeySince = Time.unscaledTime;
                if (forecastDone != null) SetForecast(null);
                forecastDone = null;
                if (order == null) return;
            }
            if (forecastDone == key || Time.unscaledTime - forecastKeySince < ForecastDelay) return;
            forecastDone = key;
            var orders = S.Plan.Select(p => p.Command).ToList();
            orders.Add(order);
            SetForecast(sim.Forecast(orders, S.Pending));
        }

        private void SetForecast(Dictionary<string, HitForecast> units)
        {
            if (hud != null) hud.ShowForecast(units);
            if (vfx != null) vfx.Forecast = units;
        }

        /// <summary>The reach of the ability being aimed, for its user as its plan leaves it and as it is aimed (Transcended, it has
        /// every Schema: SchemaSystem).</summary>
        private float AimReach(Unit unit)
        {
            var u = S.PlannedUnit(unit);
            using (sim.Schemas.Judge(u, S.Selected, S.SelectedTranscend)) return sim.ReachNow(u, S.Selected);
        }

        /// <summary>Its AreaRadius, likewise.</summary>
        private float AimRadius(Unit unit)
        {
            var u = S.PlannedUnit(unit);
            using (sim.Schemas.Judge(u, S.Selected, S.SelectedTranscend)) return u.ActionStat(S.Selected, ActionStat.AreaRadius);
        }

        /// <summary>The order to forecast and what tells it from the next ('key'); null: nothing is aimed at anyone.</summary>
        private UnitCommand ForecastOrder(Unit unit, out string key)
        {
            key = null;
            var def = S.Selected;
            if (def == null || S.Redirecting || OrderInputState.IsMove(def) || ActionBehaviors.Get(def.BehaviorId).AimsDirection) return null;
            UnitCommand order;
            string at;
            if (S.Mode == Mode.PickDestination)
            {
                if (S.PickingSecond || S.DestinationFor == null || !hoverOnGround) return null;
                order = UnitCommand.UseActionOn(unit.Id, def, S.DestinationFor.Id, hoverPoint).Transcended(S.SelectedTranscend);
                at = S.DestinationFor.Id + Spot(hoverPoint);
            }
            else if (S.Mode == Mode.PickTarget)
            {
                order = PredictedOrder(unit);
                if (order == null) return null;
                if (def.Targeting == TargetType.Position)   // the units it would catch tell one aim from another
                {
                    var caught = sim.UnitsInArea(S.PlannedUnit(unit), def, hoverPoint).Select(u => u.Id).ToArray();
                    at = caught.Length > 0 ? string.Join(",", caught) : def.Shape == AreaShape.None ? Spot(hoverPoint) : null;
                    if (at == null) return null;
                }
                else
                {
                    string why;
                    if (hovered != null && !S.CanTarget(S.PlannedUnit(unit), def, hovered, out why) && !BattleSimulation.ChaseMends(why)) return null;
                    at = order.TargetUnitId;
                }
            }
            else return null;
            key = unit.Id + "|" + def.Id + "|" + S.SelectedTranscend + "|" + sim.JournalLength + "|" + S.Plan.Count + "|" + at;
            return order;
        }

        private static string Spot(Vector3 p) { return "@" + Mathf.RoundToInt(p.x) + "," + Mathf.RoundToInt(p.y) + "," + Mathf.RoundToInt(p.z); }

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
                    var at = UnitCommand.UseActionAt(unit.Id, S.Selected, hovered != null && !AimingPoint ? hovered.Position : hoverPoint).Transcended(S.SelectedTranscend);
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

        /// <summary>A Focus order (BattleSimulation.StartWait): the usual short one, or (a held Focus button) one until its strain
        /// is gone, or LongFocusSeconds with none, that the stop menu can cut short.</summary>
        private void OrderFocus(Unit unit, bool longFocus = false)
        {
            float seconds = longFocus ? LongFocusSeconds : WaitSeconds;
            if (longFocus && RestsOffStrain(unit))
            {
                S.AddOrder(UnitCommand.Rest(unit.Id, seconds), GameText.Get("orders.plan.focus_rest", "Focus to 0 strain"), S.PlannedPosition(unit));
                return;
            }
            S.AddOrder(longFocus ? UnitCommand.Rest(unit.Id, seconds) : UnitCommand.Wait(unit.Id, seconds), (unit.IsMakina ? GameText.Format("orders.plan.wait", "Wait {0:0.00}s", seconds) : GameText.Format("orders.plan.focus", "Focus {0:0.00}s", seconds)), S.PlannedPosition(unit));
        }

        /// <summary>Would a held Focus go on until the unit's strain is gone (it has some, and can Focus it off)?</summary>
        private bool RestsOffStrain(Unit unit) { return sim != null && sim.RestSeconds(unit) > 0f; }

        // Holding the Focus button with the mouse: real time it went down (-1: not held). Let go before TranscendHoldSeconds and
        // it is the usual Focus; keep holding and it is a long one (OrderFocus).
        private float focusHoldStart = -1f;
        private float FocusHoldProgress { get { return focusHoldStart >= 0f ? Mathf.Clamp01((Time.unscaledTime - focusHoldStart) / Mathf.Max(0.05f, TranscendHoldSeconds)) : 0f; } }

        /// <summary>Every frame while the Focus button is held (reads the mouse directly, so a release the GUI never saw counts).</summary>
        private void UpdateFocusHold(Unit unit)
        {
            if (focusHoldStart < 0f) return;
            if (unit == null || !Active || S.Mode != Mode.ChooseAction || Access(unit, FocusTile) != TileAccess.Shown) { focusHoldStart = -1f; return; }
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
            resolveAt = sim.Now + sim.LandsIn(unit, def);
            return true;
        }

        /// <summary>While aiming a move (nothing queued before it) at a reachable point: who and when it would be free to act
        /// again (the walk's end). The battle timeline draws it like an aimed ability.</summary>
        public bool TryGetMovePreview(out Unit unit, out float readyAt)
        {
            unit = Current; readyAt = 0f;
            if (unit == null || S.Plan.Count > 0 || moveSeconds < 0f) return false;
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
            if (def.BehaviorId == "dash") return GameInput.DisplayFirst(GameInput.Orders.Dash);
            if (def == OrderInputState.GuardOf(unit)) return GameInput.DisplayFirst(GameInput.Orders.Block);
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
            get { return S.Mode == Mode.PickTarget && S.Selected != null && S.Selected.Targeting == TargetType.Position && !OrderInputState.IsMove(S.Selected); }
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
            float landsAt = sim.Now + sim.LandsIn(planned, def);
            return target.PhaseEndsAt - landsAt;
        }

        private static bool IsOffensive(ActionDefinition def)
        {
            return def.Damage > 0f && ActionBehaviors.Get(def.BehaviorId).RollsToHit(def);
        }

        /// <summary>What an attack on this unit would look like right now. Mirrors the sim's hit roll; it's a preview, not the roll.</summary>
        private TargetPreview Preview(Unit planned, ActionDefinition def, Unit target)
        {
            var p = new TargetPreview { Key = target.Id + "/" + def.Id, Name = target.DisplayName };
            string reason;
            if (!S.CanTarget(planned, def, target, out reason))
            {
                p.Note = BattleSimulation.ChaseMends(reason) ? GameText.Get("orders.preview.chase", "Out of reach. Click to chase: walks at them and uses it once in range") : ReasonText.Of(reason);
                return p;
            }
            if (def.Targeting != TargetType.Enemy) return p;

            float exposure = (def.IsRanged && !def.PiercesTerrain) ? sim.Visibility.GetExposure(planned, target, false) : 1f;
            float height = sim.HeightAccuracyBonus(planned, target, def);
            float bonus = height;
            bonus += ActionBehaviors.Get(def.BehaviorId).PreviewAccuracyBonus(def, def == S.Selected && S.SelectedTranscend);
            bonus += target.IncomingAccuracyBonus();
            float hitChance = Mathf.Clamp01(planned.ActionStat(def, ActionStat.Accuracy) * exposure + bonus);
            // Dodge at the moment it lands: none if the target is still stunned then (a combo).
            float? combo = ComboMargin(planned, def, target);
            float dodge = combo.HasValue && combo.Value >= 0f ? 0f : target.UnstunnedDodge();
            p.Chance = hitChance * (1f - dodge);
            p.Stat(GameText.Get("orders.preview.accuracy", "Accuracy"), hitChance);
            if (exposure < 0.995f) p.Stat(GameText.Get("orders.preview.exposure", "Exposed"), exposure);
            p.Stat(GameText.Get("orders.preview.dodge", "Dodge"), dodge);
            if (height > 0f) p.Note = GameText.Format("orders.preview.high_ground", "HIGH GROUND: +{0:0}% hit", height * 100f);
            return p;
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
            // Not in Planning Mode: there a Focus is queued like any other order (its button), not held step by step.
            bool canWait = Active && !S.Planning && S.Mode == Mode.ChooseAction && S.Plan.Count == 0 && Current != null && Access(Current, FocusTile) == TileAccess.Shown;
            if (Active && S.Planning && S.Mode == Mode.ChooseAction && Current != null && Access(Current, FocusTile) == TileAccess.Shown
                && GameInput.Take(GameInput.Orders.Focus)) { OrderFocus(Current, false); return; }   // Planning Mode: Space queues a Focus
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

        private void Update()
        {
            if (Suspended) { holdDef = null; focusHoldStart = -1f; if (holding) EndHoldWait(); }   // a tutorial popup is up: nothing held builds
            else if (!Predicting) UpdateHoldWait();
            markers.Begin();
            sightEnemies = -1;
            moveSeconds = -1f;
            moveTranscended = null;
            var unit = Current;
            UpdateKeys();
            unit = Current;   // a key may have moved orders on to the next unit
            if (!Suspended) { UpdateHold(unit); UpdateMoveHold(unit); }
            if (!Suspended) UpdateFocusHold(unit);
            UpdatePrediction(unit);
            UpdatePointer(unit);
            unit = Current;   // a click may have moved orders on too
            if (unit != null) UpdateHover();
            if (unit != null && !Suspended) UpdateFreeAim(unit);
            if (unit != null && !Suspended) UpdatePlaceTurn(unit);
            if (unit != null) Highlight(unit, SelectionColor, true);   // the unit being commanded pulses
            if (unit != null) DrawMarkers(unit);
            // The unit glows violet while an ability is held toward a Transcend, and while a Transcended one is aimed.
            if (unit != null && (HoldProgress > 0f || Transcending)) Highlight(unit, TranscendColor, true);
            markers.End();
            UpdatePlanning(unit);
            UpdateForecast(unit);
        }

        /// <summary>
        /// The plan's order trail (PlanTrail, from OrderInputState.Preview): the ghost's route on the ground, and each order
        /// numbered where it happens (a move where it ends, an ability where it is used; an order the preview says would fail
        /// in the refused colour, where the ghost was). False: no preview to draw it from.
        /// </summary>
        private bool DrawPlanTrail(Unit unit)
        {
            planTags.Clear();
            if (!S.Planning || S.Preview == null || S.Plan.Count == 0) return false;
            if (trailOf != S.Preview) { trailOf = S.Preview; trail = PlanTrail.From(S.Preview, unit, S.Plan.Where(p => p.Transcended != null).Select(p => p.Transcended)); }
            for (int i = 1, first = 0; i < trail.Route.Count; i++)   // along the ground, or straight through the air
            {
                bool flown = trail.Flown.Contains(i - 1);
                if (i + 1 < trail.Route.Count && trail.Flown.Contains(i) == flown) continue;
                DrawWay(trail.Route.GetRange(first, i - first + 1), flown, PlanColor, 0.1f);
                first = i;
            }
            Vector3 last = trail.Route[trail.Route.Count - 1];
            int ability = 0; bool failed = false;
            for (int i = 0; i < S.Plan.Count && !failed; i++)
            {
                var order = S.Plan[i];
                Vector3 at;
                Color color = PlanColor;
                if (!PlanSystem.IsAbility(order.Command)) at = order.EndPosition;
                else if (ability < trail.AbilitiesAt.Count) at = trail.AbilitiesAt[ability++];
                else if (S.Preview.Failed != null) { at = last; color = InvalidTargetColor; color.a = 1f; failed = true; }
                else break;   // past where the preview was run to
                markers.Circle(at, 0.25f, color, 0.06f);
                planTags.Add(new BattleHUD.HudTag { World = at + Vector3.up * 0.4f, Text = (i + 1).ToString(), Color = color });
            }
            return true;
        }

        /// <summary>
        /// Planning Mode on screen: the battle fades toward grey (SceneDim: all but the unit and its ghost, the markers over
        /// it) and the edges darken a little (behind the HUD); the plan's ghost (PlanGhost) acts it out on a see-through copy of
        /// the unit, from the fork the plan was played in (OrderInputState.Preview); its orders are numbered along its route.
        /// </summary>
        private void UpdatePlanning(Unit unit)
        {
            bool planning = Active && S.Planning && unit != null;
            planningDim = Mathf.MoveTowards(planningDim, planning ? 1f : 0f, Time.unscaledDeltaTime / PlanningFadeSeconds);
            float shown = Mathf.SmoothStep(0f, 1f, planningDim);
            if (hud != null) hud.Darken(this, 0f, PlanningEdgeDark * shown);
            if (hud != null) hud.Tags(this, planning ? planTags : null);
            if (ghost == null && Director != null) ghost = new PlanGhost(Director);
            if (ghost != null)
            {
                var view = planning && S.Preview != null && Director != null ? Director.FindView(unit.Id) : null;
                if (view != null) ghost.Show(S.Preview, view, unit); else ghost.Hide();
                ghost.Tick(Time.unscaledDeltaTime);
            }
            UpdatePlanningFade(unit, shown);
        }

        /// <summary>The battle faded toward grey by 'amount' (0..1 of PlanningFade), all but the unit and its ghost.</summary>
        private void UpdatePlanningFade(Unit unit, float amount)
        {
            var cam = Camera.main;
            if (amount <= 0.001f || cam == null)
            {
                if (fadeSparesUnit != null || fadeSparesGhost != null) { planningFade.Spare(null); fadeSparesUnit = null; fadeSparesGhost = null; }
                planningFade.Set(cam, Color.clear);
                markers.Queue = null;
                return;
            }
            var own = unit != null && Director != null ? Director.FindView(unit.Id) : fadeSparesUnit;
            var copy = ghost != null ? ghost.View : null;
            if (own != fadeSparesUnit || copy != fadeSparesGhost)
            {
                fadeSparesUnit = own; fadeSparesGhost = copy;
                planningFade.Spare(new[] { own, copy });
            }
            var sheet = Palette.PlanFade;
            sheet.a = PlanningFade * amount;
            planningFade.Set(cam, sheet);
            markers.Queue = SceneDim.OverQueue;
        }

        private void OnDestroy()
        {
            if (ghost != null) ghost.Dispose();
            planningFade.Clear();
            if (hud != null) { hud.Darken(this, 0f, 0f); hud.Tags(this, null); }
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
            Vector3 toward = from + d.normalized * Mathf.Max(1f, AimReach(unit));
            S.AddOrder(UnitCommand.UseActionToward(unit.Id, S.Selected, toward).Transcended(S.SelectedTranscend), GameText.Format("orders.plan.aimed", "{0} (aimed)", S.Selected.DisplayName), from);
        }

        /// <summary>The free-aim cone toward the cursor, filling as the button is held; the unit it would take now is lit.</summary>
        private void DrawFreeAimCone(Unit unit, Vector3 from)
        {
            Vector3 d = hoverPoint - from; d.y = 0f;
            if (d.sqrMagnitude < 1e-4f) return;
            d.Normalize();
            float range = AimReach(unit), k = Mathf.Clamp01((Time.unscaledTime - aimHoldStart) / Mathf.Max(0.05f, FreeAimSeconds));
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

        // The hovered move's time (-1 = none) and where along the route its label goes (refreshed every Update).
        private float moveSeconds = -1f;
        private TranscendedRoute moveTranscended;   // it is a Transcended Move, going this way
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
                // An enemy under the cursor is aimed at, not blocking the preview; past its range, it goes as far that way as it reaches.
                hoverPoint = sim.ClampAim(Current, S.Selected, S.PlannedPosition(Current), AimPoint(Current, GameInput.PointerPosition, hit, hovered));
                hoverOnGround = true;
            }
            if (S.Mode == Mode.PickDestination)
            {
                hoverPoint = DestinationPoint(hit);
                if (!S.PickingSecond && S.DestinationFor != null) hoverPoint = sim.ClampDestination(S.Selected, S.DestinationFor, hoverPoint);
            }
        }

        /// <summary>
        /// A range ring of 'range' around 'from', drawn at the height of 'at' (the point or unit being aimed at), so it stays
        /// visible on raised or lower ground and shows the real reach there. Range is a 3D distance, so at a different height the
        /// ring is narrower (sqrt(range^2 - height^2)); 'flat' reaches (dashes, destinations) are measured across the ground
        /// and keep their radius. The ring at the unit's own height stays, faint, for reference.
        /// </summary>
        private void RangeRing(Vector3 from, float range, Vector3? at, bool flat, Color color, float width)
        {
            float dy = at.HasValue && !(flat && OrderInputState.FlatDistance(from, at.Value) > range + 0.05f) ? at.Value.y - from.y : 0f;
            if (Mathf.Abs(dy) < 0.1f) { markers.Circle(from, range, color, width, 96); return; }
            float r = flat ? range : Mathf.Sqrt(Mathf.Max(0f, range * range - dy * dy));
            var faint = color; faint.a *= 0.3f;
            markers.Circle(from, range, faint, width * 0.6f, 96);
            markers.Circle(new Vector3(from.x, at.Value.y, from.z), r, color, width, 96);
        }

        // The ability whose button the cursor was last over (set in ShowTip, drawn the next frame) and that frame.
        private ActionDefinition hoverReachDef;
        private int hoverReachFrame = -10;

        /// <summary>
        /// While the cursor is on an ability's button: its reach from where the unit will be (its Range, as aiming would show
        /// it) and the area around the unit it can hit (AreaRadius, for a cone or when the behavior centres it on the user).
        /// </summary>
        private void DrawHoveredReach(Unit unit, Vector3 from)
        {
            var def = hoverReachDef;
            if (def == null || Time.frameCount - hoverReachFrame > 1 || !unit.Actions.Contains(def)) return;
            float range = def.BehaviorId == "dash" ? sim.DashReach(S.PlannedUnit(unit)) : sim.ReachNow(unit, def);
            bool cone = def.Shape == AreaShape.Cone;   // reaches as far as its area, not its Range
            if (range > 0f && !cone && !ActionBehaviors.Get(def.BehaviorId).AimsDirection)
            {
                RangeRing(from, range, null, false, HoveredReachColor, 0.08f);
            }
            float radius = unit.ActionStat(def, ActionStat.AreaRadius);
            if (radius > 0f && (cone || ActionBehaviors.Get(def.BehaviorId).AreaAroundUser(def))) markers.Circle(from, radius, AreaPreviewColor, 0.07f, 96);
        }

        private void DrawMarkers(Unit unit)
        {
            Vector3 from = S.PlannedPosition(unit);
            markers.Circle(unit.Position, unit.BodyRadius + 0.35f, SelectionColor, 0.07f);

            // The plan so far: the ghost's route with each order numbered on it (or, with no preview, routes for queued moves)
            // and a ring where the unit will end up.
            if (!DrawPlanTrail(unit)) foreach (var p in S.Plan) if (p.Path != null) DrawWay(p.Path, p.Transcended != null && p.Transcended.Air, PlanColor, 0.06f);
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
                    DrawHoveredReach(unit, from);   // while an ability's button is hovered
                    break;

                case Mode.PickTarget:
                {
                    if (aimHoldStart >= 0f) { DrawFreeAimCone(unit, from); break; }   // holding to aim freely: the cone, filling
                    Color aim = S.SelectedTranscend ? TranscendColor : SelectionColor;
                    if (S.Selected.BehaviorId == "dash")
                    {
                        // Dash: its reach, and where it would land from where the unit will be.
                        var dasher = S.PlannedUnit(unit);
                        Vector3? dashAt = hoverOnGround ? sim.DashDestination(dasher, hoverPoint, S.SelectedTranscend) : (Vector3?)null;   // the ring is at the height it would land at, not the cursor's
                        if (S.SelectedTranscend) RangeRing(from, sim.DashReach(dasher), dashAt, true, RangeColor, 0.03f);   // the plain reach, for comparison
                        RangeRing(from, sim.DashReach(dasher, S.SelectedTranscend), dashAt, true, S.SelectedTranscend ? TranscendColor : RangeColor, 0.05f);
                        if (dashAt.HasValue)
                        {
                            markers.Segment(from, dashAt.Value, aim, 0.08f);
                            markers.Circle(dashAt.Value, unit.BodyRadius, aim, 0.05f);
                        }
                        break;
                    }
                    if (ActionBehaviors.Get(S.Selected.BehaviorId).AimsDirection)
                    {
                        if (hoverOnGround) DrawShield(unit, from, hoverPoint - from, aim);
                        break;
                    }
                    if (S.Redirecting) { DrawRedirectMarkers(unit); break; }
                    // Reach is measured in 3D, so the ring follows the height of whatever is being aimed at (see RangeRing).
                    Vector3? aimedAt = S.Selected.Targeting == TargetType.Position ? (hoverOnGround ? hoverPoint : (Vector3?)null) : hovered != null ? hovered.Position : hoverOnGround ? hoverPoint : (Vector3?)null;
                    if (S.Selected.Shape != AreaShape.Line) RangeRing(from, AimReach(unit), aimedAt, false, S.SelectedTranscend ? TranscendColor : RangeColor, 0.06f);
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
                        bool hold = !ok && BattleSimulation.ChaseMends(reason);
                        bool isHovered = hovered != null && hovered.Id == other.Id;
                        markers.Circle(other.Position, other.BodyRadius + 0.3f, ok ? ValidTargetColor : hold ? HoldColor : InvalidTargetColor, isHovered ? 0.12f : 0.05f);
                        if (isHovered && hold)
                        {
                            // Out of reach: it walks in, or (melee, on a ledge or in the air) goes at it on a Transcended Move.
                            TranscendedRoute way; string no;
                            if (!S.Selected.IsRanged && S.Plan.Count == 0 && other.TranscendedFlight == null && !sim.WalksInReach(unit, other, S.Selected, pathScratch) && sim.TranscendedMoves.CanReach(unit, other, out way, out no))
                                DrawTranscendedMove(unit, way, HoldColor);
                            else markers.Segment(from, other.Position, HoldColor, 0.03f);
                        }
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
                        RangeRing(from, AimReach(unit), hovered != null ? hovered.Position : (Vector3?)null, false, RangeColor, 0.06f);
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
                    markers.Segment(who.Position, hoverPoint, aim, 0.06f);
                    markers.Circle(hoverPoint, who.BodyRadius, aim, 0.06f);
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
                    Vector3 throwTo = sim.ClampShove(throwFrom, throwFrom + dir * sim.Grapples.ThrowReach(unit));
                    markers.Segment(throwFrom, throwTo, InvalidTargetColor, 0.06f);
                    markers.Circle(throwTo, held.BodyRadius, InvalidTargetColor, 0.05f);
                    break;
                }

                case Mode.PickMove:
                    from = S.PlannedPosition(unit);
                    if (S.MoveTranscend)
                    {
                        string blocked;
                        var way = hoverOnGround ? sim.TranscendedMoves.Plan(S.PlannedUnit(unit), from, hoverPoint, out blocked) : null;
                        if (way != null) { DrawTranscendedMove(unit, way, TranscendColor); DrawSightFrom(unit, way.End); }
                        else if (hoverOnGround) markers.Circle(hoverPoint, unit.BodyRadius, InvalidTargetColor, 0.05f);
                        break;
                    }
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

        /// <summary>A Transcended Move's jagged way, where it ends, and (its label) how long it takes.</summary>
        private void DrawTranscendedMove(Unit unit, TranscendedRoute way, Color color)
        {
            DrawWay(way.Plain, way.Air, color, 0.06f);   // it will stray from it, but that isn't for the player to work out
            markers.Circle(way.End, unit.BodyRadius, color, 0.05f);
            moveSeconds = sim.TranscendedMoves.SecondsFor(unit, way);
            moveLabelAt = way.Air ? FlightSystem.Along(way.Plain, FlightSystem.Length(way.Plain) * 0.5f) : Midway(way.Plain);
            moveTranscended = way;
        }

        /// <summary>A way to somewhere: over the ground, or 'air', straight from point to point.</summary>
        private void DrawWay(List<Vector3> path, bool air, Color color, float width)
        {
            markers.Polyline(air ? path : sim.Terrain.Drape(path), color, width);
        }

        /// <summary>A shield held toward 'toward': the shield itself as it would hover there (CombatVfx.ShowShield), and the side it
        /// covers (GuardRules.Arc): its arc in front of the unit, and faint lines out along its edges.</summary>
        private void DrawShield(Unit unit, Vector3 from, Vector3 toward, Color color)
        {
            toward.y = 0f;
            if (toward.sqrMagnitude < 0.01f) return;
            toward.Normalize();
            if (vfx != null && Director != null) vfx.ShowShield(Director.FindView(unit.Id), from, toward);
            float half = sim.Rules.Guards.Arc * 0.5f, near = unit.BodyRadius + 0.45f, far = near + 2.5f;
            var arc = new List<Vector3>();
            for (int i = 0; i <= 16; i++) arc.Add(from + Quaternion.Euler(0f, Mathf.Lerp(-half, half, i / 16f), 0f) * toward * near);
            markers.Polyline(arc, color, 0.1f);
            var faint = color; faint.a *= 0.4f;
            foreach (float side in new[] { -half, half })
            {
                Vector3 way = Quaternion.Euler(0f, side, 0f) * toward;
                markers.Segment(from + way * near, from + way * far, faint, 0.04f);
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
            Color c = SelectionColor;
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
                var edge = WorldMarkers.ConeOutline(from, hoverPoint - from, AimRadius(unit), S.Selected.ConeAngle);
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
                float aimDist = Mathf.Min(Vector3.Distance(Flat(from), Flat(hoverPoint)), AimReach(unit));
                Vector3 bend = LinePoint(from, dir, aimDist), end = LinePoint(from, dir, AimReach(unit));
                markers.Polyline(new[] { from + side, bend + side, end + side, end - side, bend - side, from - side, from + side }, SelectionColor, 0.05f);
                markers.Circle(hoverPoint, 0.3f, SelectionColor, 0.05f, 24);
            }
            else
            {
                float radius = S.Selected.AreaRadius > 0f ? AimRadius(unit) : 0.5f;
                markers.Circle(hoverPoint, radius, SelectionColor, 0.06f, 64);
                if (S.Selected.Shape != AreaShape.Circle) return;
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

        // ------------------------------------------------------------------ panel (UI Toolkit: OrdersView draws an OrdersFrame)

        /// <summary>
        /// Orders are on hold (a tutorial popup is waiting to be read): the panel still shows, greyed out, but no click, key or
        /// held key does anything.
        /// </summary>
        public bool Suspended { get; set; }

        /// <summary>
        /// Which order tiles 'unit' has on its panel (a tutorial adding them one by one): an ability by its id, Move as "move",
        /// Focus as "focus". Hidden tiles are left off the panel and their keys do nothing.
        /// Null: every tile shows.
        /// </summary>
        public System.Func<Unit, string, TileAccess> TileFilter;
        /// <summary>Which tiles pulse (outlined: a tutorial pointing at them). Null: none.</summary>
        public System.Func<Unit, string, bool> TilePulse;
        /// <summary>The id of the tile under the cursor (as TileFilter names it), or null.</summary>
        public string HoveredTile { get; private set; }

        private TileAccess Access(Unit unit, string id) { return TileFilter != null && unit != null ? TileFilter(unit, id) : TileAccess.Shown; }
        private bool Hidden(Unit unit, string id) { return Access(unit, id) == TileAccess.Hidden; }

        /// <summary>A tile's id and pulse (TilePulse).</summary>
        private void Filtered(OrderTileSpec t, Unit unit, string id)
        {
            t.Id = id;
            t.Pulse = TilePulse != null && TilePulse(unit, id);
        }

        [Header("UI")]
        [Tooltip("The orders UI document (Assets/UI/Orders/Orders.uxml), on the BattleRoot prefab's UI/Orders.")]
        public UIDocument Document;

        private OrdersView view;
        private readonly OrdersFrame frame = new OrdersFrame();
        private Unit frameUnit;          // whose orders the frame's controls give
        private OrderControl pressed;    // the control the left button went down on (it acts on the release over it)

        private OrdersView View { get { return view ?? (view = new OrdersView(Document)); } }

        /// <summary>
        /// Every frame, the pointer: a press on a tile or button (OrdersView.ControlAtPointer) acts on the press (a hold that
        /// may become a Transcend or a long Focus) or on the release over it; a press anywhere off the interface
        /// (UiPointer.OverUi) is a click in the world (picking a target, a point, a move; held, a free aim). A right-click off
        /// the interface backs out, but only a click: a right-drag turns the camera, and the release that ends a prediction is the
        /// prediction's.
        /// </summary>
        private void UpdatePointer(Unit unit)
        {
            var orders = GameInput.Orders;
            if (Predicting) { if (orders.Context.WasReleasedThisFrame()) suppressBack = false; pressed = null; return; }   // the prediction has the mouse
            if (Suspended || UiDeclutter.On || UiModal.Open || unit == null || !Active) { pressed = null; return; }
            bool mine = frameUnit == unit;   // the controls on screen are this unit's
            if (orders.Select.WasPressedThisFrame())
            {
                var c = mine ? View.ControlAtPointer(false) : null;
                pressed = null;
                if (c != null)
                {
                    if (!c.Enabled) { }
                    else if (c.Down != null) c.Down();
                    else pressed = c;
                }
                else if (!UiPointer.OverUi)
                {
                    // A single-target ability: the click waits for the release (a click), or held FreeAimSeconds it is aimed freely.
                    if (FreeAimable()) { aimHoldStart = Time.unscaledTime; aimHoldScreen = GameInput.PointerPosition; }
                    else if (S.Mode != Mode.ChooseAction) HandleWorldClick(unit, GameInput.PointerPosition);
                    else if (inspector != null && hovered != null && hovered.Team != unit.Team) inspector.Show(hovered, sim);   // nothing being aimed: a close look at the enemy
                }
            }
            if (orders.Select.WasReleasedThisFrame() && pressed != null)
            {
                var c = pressed;
                pressed = null;
                if (mine && c.Enabled && c.Click != null && View.ControlAtPointer(false) == c) c.Click();
            }
            if (orders.Context.WasReleasedThisFrame())
            {
                if (suppressBack) suppressBack = false;   // the end of a prediction's hold
                else if (!UiPointer.OverUi && (Rig == null || !Rig.RightDragged)) S.Back();
            }
        }

        private void LateUpdate()
        {
            var v = View;
            if (!v.Ready()) { BottomReserved = 0f; return; }
            var unit = Active ? Current : null;
            if (UiModal.Open || UiDeclutter.On || (inspector != null && inspector.Open) || (unit == null && !holding))
            {
                // An enemy is being looked at, a screen is up over the battle, Alt shows only the battle and its bars, or nobody is giving orders.
                v.Hide();
                v.ShowTip(null, new Rect());
                BottomReserved = 0f;
                frameUnit = null;
                HoveredTile = null;
                return;
            }
            frame.Clear();
            frameUnit = unit;
            BuildFrame(unit);
            v.Render(frame, Suspended, TranscendColor);
            var pb = v.PanelBounds;
            BottomReserved = pb.height > 0f ? (v.Height - pb.y) / v.GuiToPanel : 0f;   // from its top to the bottom of the screen
            ShowTip(unit);
        }

        private void BuildFrame(Unit unit)
        {
            if (holding && Dir != null) frame.HoldTimer = GameText.Format("orders.preview.focusing", "Focusing (Space)   +{0:0.00}s", Dir.PlaybackClock - holdStartClock);
            if (unit == null) return;
            var viewed = S.ViewingUnit;
            if (viewed != null) { BuildViewing(viewed); return; }

            TranscendOverlay();
            Marker(unit);
            if (S.Mode == Mode.PickTarget && S.Selected != null) ComboLabels(unit);
            if (S.Mode == Mode.PickMove || S.Mode == Mode.PickTarget) MoveLabel();

            frame.Panel = true;
            frame.PanelWidth = PanelWidth;
            frame.Header = Header(unit);
            frame.HintIsMessage = !string.IsNullOrEmpty(S.Message);
            frame.Hint = frame.HintIsMessage ? S.Message : Hint();
            switch (S.Mode)
            {
                case Mode.ChooseAction: BuildChooseAction(unit); break;
                case Mode.PickDash: break;   // header and hint only: the dash is picked in the world
                case Mode.Mesmer: BuildMesmer(unit); break;
                case Mode.Grapple: BuildGrapple(unit); break;
                default: BuildPicking(); break;
            }

            if (S.Mode == Mode.PickTarget && S.Selected != null && S.Selected.Targeting != TargetType.Position && hovered != null)
            {
                frame.Target = Preview(S.PlannedUnit(unit), S.Selected, hovered);
                if (hud != null) frame.TargetPlate = hud.BarsOf(hovered.Id);
            }
            if (S.Mode == Mode.PickMove && sightEnemies >= 0)
                frame.CursorText = GameText.Format("orders.preview.in_sight", "In sight: {0} enem{1}, {2} all{3}", sightEnemies, sightEnemies == 1 ? "y" : "ies", sightAllies, sightAllies == 1 ? "y" : "ies");
        }

        /// <summary>
        /// The ability popups: the hovered control's (an ability's numbers are this unit's, upgrades and statuses in), with
        /// the details key held, its numbers and the abilities it casts or opens (AbilityDetails); none while
        /// an ability is being aimed, so the battle stays in view. Hovering an ability also shows its reach
        /// in the world (DrawHoveredReach).
        /// </summary>
        private void ShowTip(Unit unit)
        {
            List<TipContent> tips = null;
            var anchor = new Rect();
            var c = unit != null ? View.ControlAtPointer(true) : null;
            HoveredTile = c is OrderTileSpec ? ((OrderTileSpec)c).Id : null;
            if (c != null && c.TipDef != null) { hoverReachDef = c.TipDef; hoverReachFrame = Time.frameCount; }
            bool aiming = (S.Mode == Mode.PickTarget || S.Mode == Mode.PickDestination) && S.Selected != null;
            if (c != null && c.TipDef != null && !aiming)
            {
                tips = TipContent.Group(c.TipDef, AbilityDetails.Held, unit, sim);
                tips[0].Warning = c.TipWarning;
                anchor = View.BoundsOf(c);
            }
            else if (c != null && c.TipPassive != null && !aiming)
            {
                tips = TipContent.Passive(c.TipPassive, AbilityDetails.Held, unit.Definition, sim);
                anchor = View.BoundsOf(c);
            }
            else if (c != null && c.TipTitle != null && !aiming)
            {
                tips = new List<TipContent> { new TipContent { Title = c.TipTitle, Body = c.TipBody, Stats = c.TipStats, Warning = c.TipWarning } };
                anchor = View.BoundsOf(c);
            }
            View.ShowTip(tips, anchor);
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
                    float range = S.Selected.BehaviorId == "dash" ? sim.DashReach(S.PlannedUnit(unit), S.SelectedTranscend) : AimReach(unit);
                    return S.Selected.Targeting == TargetType.Position
                        ? ActionBehaviors.Get(S.Selected.BehaviorId).AimsDirection ? GameText.Format("orders.header.pick_direction", "{0}: click a direction for {1}", unit.DisplayName, name)
                        : GameText.Format("orders.header.pick_point", "{0}: click a point for {1} (range {2:0.#}m)", unit.DisplayName, name, range)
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
                    if (S.Planning) return GameText.Format("orders.hint.planning", "Planning: each order queues behind the last, and the ghost acts them out. {0} or {1}: send   {2}: undo   {3}: leave",
                        GameInput.Display(GameInput.Orders.Queue), GameInput.Display(GameInput.Orders.Confirm), GameInput.Display(GameInput.Orders.Undo), GameInput.Display(GameInput.Orders.Back));
                    var followup = Current != null ? S.Followup(Current) : null;
                    if (followup != null) return S.FollowupOpen(Current, followup) ? GameText.Format("orders.hint.followup_open", "Press {0}: {1} again, no aiming. Hold Space to focus.", FollowupKeyName(Current, followup), followup.DisplayName)
                                                                  : GameText.Format("orders.hint.followup", "Press {0} again: {1} on the same target. Hold Space to focus.", FollowupKeyName(Current, followup), followup.DisplayName);
                    return GameText.Format("orders.hint.choose", "Keys 1-0, - = [ ] abilities, G dash; hold one to Transcend it. {0}: Planning Mode, to queue several orders. Hold Space to focus (sheds strain).", GameInput.Display(GameInput.Orders.Queue));
                }
                case Mode.Mesmer: return GameText.Get("orders.hint.mesmer", "Keep striking, or stop and give a normal order. Any other order ends the counter.");
                case Mode.Grapple: return GameText.Get("orders.hint.grapple", "1 keep headbutting, click or 2 throw now (toward the cursor), F move while carrying them.");
                case Mode.PickDestination: return S.PickingSecond ? GameText.Get("orders.hint.pick_second", "Click the second unit. Right-click or Esc to pick another first unit.") : GameText.Get("orders.hint.pick_destination", "Click a point inside the ring. Right-click or Esc to pick another unit.");
                default:
                    return S.Redirecting ? GameText.Get("orders.hint.redirect", "Click an enemy the bullet can see (green) to send it on. Esc or Stop ends it.")
                         : S.Releasing ? GameText.Get("orders.hint.charging", "Hold Space to keep charging (time runs slowly). Click to release it there. F walks on charging (slowed).")
                         : S.Planning && S.Mode == Mode.PickMove ? GameText.Get("orders.hint.pick_planning", "Click ground to queue a stop on the walk, or pick another order. Right-click or Esc to go back.")
                                     : GameText.Get("orders.hint.pick", "Right-click or Esc to go back.");
            }
        }

        // The orders panel is along the bottom of the screen, centred, clear of the unit panel in the corner; its buttons are
        // tiles sized so one row usually holds them all.
        private const float PanelMaxWidth = 1050f, PanelMinWidth = 480f;
        private const float ButtonWidth = 128f;    // the plan's Confirm / Undo / Clear
        private const float TileMinWidth = 78f, TileMaxWidth = 120f;
        private const float ButtonGap = 4f;

        private float PanelWidth { get { return Mathf.Clamp(View.Width - 2f * UnitPanel.Room, PanelMinWidth, PanelMaxWidth); } }

        /// <summary>GUI height the orders panel takes at the bottom of the screen (0 when hidden), for other overlays to stay clear of.</summary>
        public static float BottomReserved { get; private set; }

        // This frame's tile layout (see LayoutTiles).
        private float tileWidth = TileMinWidth, tileRowOffset;
        private int tilesPerRow = 1, tileCount, topTiles;

        /// <summary>
        /// Does 'def' go in the top row, with the universal actions (Move, Dash, Focus): the basic attack, the guard in the
        /// Block slot, and abilities the unit has only for now (Unit.TemporaryActions)? The class's own abilities go below.
        /// </summary>
        private static bool InTopRow(Unit unit, ActionDefinition def)
        {
            return def.Id == unit.BasicAttackId || ActionBehaviors.Get(def.BehaviorId).TakesBlockSlot || unit.TemporaryActions.Contains(def.Id);
        }

        /// <summary>The top row's tiles: its slots, then Move (not for a Makina), Dash, Focus / Wait (those TileFilter shows).</summary>
        private int TopTileCount(Unit unit)
        {
            int focus = Hidden(unit, FocusTile) ? 0 : 1;
            if (OrderInputState.AbilitySetStatus(unit) != null) return focus;   // a swapped-in set (PEERING): Focus only, its abilities below
            var dash = OrderInputState.DashOf(unit);
            return OrderInputState.Slots(unit).Count(a => InTopRow(unit, a) && !Hidden(unit, a.Id)) + (dash != null && !Hidden(unit, dash.Id) ? 1 : 0)
                   + (unit.IsMakina || Hidden(unit, MoveTile) ? 0 : 1) + focus;
        }

        /// <summary>The class abilities' tiles (the rows under the top one).</summary>
        private int ClassTileCount(Unit unit) { return OrderInputState.Slots(unit).Count(a => !InTopRow(unit, a) && !Hidden(unit, a.Id)); }

        /// <summary>TileFilter's names for the Move and Focus tiles.</summary>
        public const string MoveTile = "move", FocusTile = "focus";

        /// <summary>The tile index the class abilities start at: the first of the row after the top row's.</summary>
        private int ClassRowStart(Unit unit) { return Mathf.CeilToInt(TopTileCount(unit) / (float)tilesPerRow) * tilesPerRow; }

        /// <summary>Tile width and columns for this unit's buttons: as wide as the longer of the two parts fits (within bounds),
        /// rows centred.</summary>
        private void LayoutTiles(Unit unit)
        {
            passiveColumns = Mathf.CeilToInt(PassivesOf(unit).Count / (float)PassivesPerColumn);
            float inner = PanelWidth - 20f - PassivesWidth;
            tileCount = Mathf.Max(TopTileCount(unit), ClassTileCount(unit));
            int across = Mathf.Max(1, tileCount);   // none at all: a tutorial hasn't added any yet
            tileWidth = Mathf.Clamp((inner - ButtonGap * (across - 1)) / across, TileMinWidth, TileMaxWidth);
            tilesPerRow = Mathf.Max(1, Mathf.FloorToInt((inner + ButtonGap) / (tileWidth + ButtonGap)));
            int cols = Mathf.Min(tilesPerRow, across);
            tileRowOffset = PassivesWidth + (inner - (cols * tileWidth + (cols - 1) * ButtonGap)) / 2f;
        }

        // The unit's passives: small tiles of their own in the panel's bottom left corner, under a title.
        private const float PassiveSize = 36f, PassiveGap = 3f, PassiveTitle = 14f;
        private const int PassivesPerColumn = 2;
        private int passiveColumns;
        private float PassivesWidth { get { return passiveColumns > 0 ? Mathf.Max(56f, passiveColumns * (PassiveSize + PassiveGap)) + 8f : 0f; } }

        /// <summary>The passives 'unit' has to show: its own (by id), and always-on abilities.</summary>
        private List<object> PassivesOf(Unit unit)
        {
            var list = new List<object>();
            if (unit.Passives != null) foreach (var id in unit.Passives) if (!PassiveDisplay.IsHidden(id) && !Hidden(unit, id)) list.Add(id);
            foreach (var a in unit.Actions) if (a != null && a.InnatePassive && !Hidden(unit, a.Id)) list.Add(a);
            return list;
        }

        private void BuildPassives(Unit unit)
        {
            var passives = PassivesOf(unit);
            if (passives.Count == 0) return;
            int rows = Mathf.Min(PassivesPerColumn, passives.Count);
            frame.TilesHeight = Mathf.Max(frame.TilesHeight, PassiveTitle + rows * (PassiveSize + PassiveGap));
            frame.PassivesAt = new Rect(0f, frame.TilesHeight - rows * (PassiveSize + PassiveGap) - PassiveTitle, PassivesWidth - 8f, rows * (PassiveSize + PassiveGap) + PassiveTitle);
            for (int i = 0; i < passives.Count; i++)
            {
                var a = passives[i] as ActionDefinition;
                string id = passives[i] as string, name = a != null ? a.DisplayName : PassiveDisplay.NameOf(id);
                var t = frame.Tile();
                t.Passive = true;
                t.Rect = new Rect(i / PassivesPerColumn * (PassiveSize + PassiveGap), frame.PassivesAt.y + PassiveTitle + i % PassivesPerColumn * (PassiveSize + PassiveGap), PassiveSize, PassiveSize);
                t.Icon = a != null ? a.Icon : PassiveCatalog.IconOf(id);
                t.Name = UnitPanel.Initials(name);
                t.TipDef = a;
                t.TipPassive = id;
                Filtered(t, unit, a != null ? a.Id : id);
            }
        }

        private int ButtonRows(Unit unit) { return Mathf.CeilToInt(TopTileCount(unit) / (float)tilesPerRow) + Mathf.CeilToInt(ClassTileCount(unit) / (float)tilesPerRow); }

        /// <summary>A top-row tile (index below topTiles), in the tile area: each of its rows centred on the tiles it has.</summary>
        private Rect TopRect(int index)
        {
            int row = index / tilesPerRow, col = index % tilesPerRow;
            int inRow = Mathf.Min(tilesPerRow, topTiles - row * tilesPerRow);
            float inner = PanelWidth - 20f - PassivesWidth;
            float offset = PassivesWidth + (inner - (inRow * tileWidth + (inRow - 1) * ButtonGap)) / 2f;
            return new Rect(offset + col * (tileWidth + ButtonGap), row * (ButtonHeight + ButtonGap), tileWidth, ButtonHeight);
        }

        /// <summary>A class ability's tile (index from ClassRowStart), in the tile area: rows lined up under the widest.</summary>
        private Rect ButtonRect(int index)
        {
            int row = index / tilesPerRow, col = index % tilesPerRow;
            return new Rect(tileRowOffset + col * (tileWidth + ButtonGap), row * (ButtonHeight + ButtonGap), tileWidth, ButtonHeight);
        }

        /// <summary>
        /// One ability's tile. Abilities that can be Transcended act on release (or Transcend when held, see UpdateHold), so
        /// their press starts a hold (Down) instead of a click; a violet stripe marks them, and a bar fills along the bottom
        /// while one is held. A damaging one has a stripe on the right for its impact (blue light, red heavy). The follow-up
        /// its key would re-cast has a gold frame, a linked ability open now a cyan one.
        /// </summary>
        private void AbilityTile(Unit unit, ActionDefinition def, Rect rect, string key, ActionDefinition followup)
        {
            bool usable; string why;
            string detail = S.ActionDetail(unit, def, out usable, out why);
            var t = frame.Tile();
            t.Rect = rect;
            t.Key = key;
            t.Name = ActionBehaviors.Get(def.BehaviorId).NameFor(unit, def);   // a staged follow-up goes by its stage's name (Scepter Of Tyranny)
            t.Enabled = usable;
            t.TipDef = def;
            t.TipWarning = usable ? null : GameText.Format("orders.button.cant_use", "Can't use now: {0}", ReasonText.Of(why));
            // An open follow-up in its opener's slot; not an ability of a swapped-in set (PEERING), which has slots of its own.
            var set = OrderInputState.AbilitySetStatus(unit);
            bool chainStage = OrderInputState.IsChainStage(unit, def) && (set == null || !OrderInputState.InAbilitySet(def, set));
            bool openFollowup = usable && S.FollowupOpen(unit, def);   // open by itself (Baneful Domain), even with another follow-up up
            bool linkedNow = usable && sim.LinkedOpenFor(unit, def);   // a linked ability (cyan), stage of a chain or not
            if (!linkedNow && (def == followup || chainStage || openFollowup))
            {
                string tag = chainStage || openFollowup ? GameText.Get("orders.button.followup_tag", "follow-up") : GameText.Get("orders.button.again_tag", "again");
                detail = string.IsNullOrEmpty(detail) ? tag : tag + " · " + detail;
                t.Frame = OrderTileFrame.Followup;
            }
            else if (linkedNow)
            {
                string linkedTag = GameText.Get("orders.button.linked_tag", "linked");
                detail = string.IsNullOrEmpty(detail) ? linkedTag : linkedTag + " · " + detail;
                t.Frame = OrderTileFrame.Linked;
            }
            if (MindscorchBehavior.Burned(unit, def.Id))
            {
                // Burned out for the battle: still on the bar, in red, so the player sees what was lost.
                detail = GameText.Get("orders.button.scorched_tag", "mindscorched");
                t.Frame = OrderTileFrame.Scorched;
            }
            t.Detail = detail;
            t.Icon = def.Icon;   // a picture if it has one: alone in the top row, over its name below
            t.Captioned = !(InTopRow(unit, def) || OrderInputState.IsMove(def));
            // No cooldown wipe while a follow-up of it is still there to use (its chain ignores the cooldown), or while a plan
            // is being built (a later order's cooldowns aren't known yet).
            bool followupLeft = def == followup || chainStage || openFollowup || ActionBehaviors.Get(def.BehaviorId).IgnoresCooldown(sim, unit, def, null);
            if (!followupLeft && S.Plan.Count == 0) t.Cooldown = CooldownLeft(unit, def);
            if (unit.ActionStat(def, ActionStat.Damage) > 0f) t.Impact = sim.ImpactOf(unit, def);   // DENSITY shows them Heavy
            if (def == holdDef) t.Hold = HoldProgress;
            t.Empowered = Empowerment.IsEmpowered(unit, def.Id);   // its outline pulses
            if (S.CanTranscendNow(def))
            {
                t.Transcendable = true;
                t.Down = () => BeginHold(def, null);   // acts on release, or Transcends if held
            }
            else t.Click = () => S.PressAbility(unit, def);   // like its key: an open follow-up repeats on the same target
            Filtered(t, unit, def.Id);
        }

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

        private void BuildChooseAction(Unit unit)
        {
            LayoutTiles(unit);
            frame.TilesHeight = ButtonRows(unit) * (ButtonHeight + ButtonGap) - ButtonGap;
            // The top row: the basic attack and the guard, Move, Dash, Focus, and abilities had only for now; the class's own
            // abilities on the rows below it. Each slot keeps its hotkey whichever row it is in.
            int index = 0, classIndex = ClassRowStart(unit);
            topTiles = TopTileCount(unit);   // the top row's tiles are centred on their own (TopRect)
            var followup = S.Followup(unit);
            var slots = OrderInputState.Slots(unit);
            for (int s = 0; s < slots.Count; s++)
            {
                var def = slots[s];
                if (!InTopRow(unit, def) || def.Id != unit.BasicAttackId || Hidden(unit, def.Id)) continue;   // the basic attack first
                AbilityTile(unit, def, TopRect(index++), SlotKey(s), followup);
            }
            for (int s = 0; s < slots.Count; s++)
            {
                var def = slots[s];
                if (InTopRow(unit, def) || Hidden(unit, def.Id)) continue;
                AbilityTile(unit, def, ButtonRect(classIndex++), SlotKey(s), followup);
            }
            string cantMove = S.CantMove(unit);
            bool swappedSet = OrderInputState.AbilitySetStatus(unit) != null;   // PEERING: its abilities and Focus, no Move or Dash
            if (!unit.IsMakina && !swappedSet && !Hidden(unit, MoveTile))   // a Makina can't move
            {
                var t = frame.Tile();
                t.Rect = TopRect(index++);
                t.Key = GameInput.DisplayFirst(GameInput.Orders.Move);
                t.Name = GameText.Get("orders.button.move", "Move");
                t.Detail = cantMove ?? GameText.Format("orders.button.move_tile", "{0:0.#} m/s", unit.EffectiveMoveSpeed());
                t.Icon = MoveIcon;
                t.Enabled = cantMove == null;
                t.TipTitle = t.Name;
                t.TipBody = StatusRichText.Format(GameText.Get("orders.button.move_tip", "Move to a location. Transcend this ability to drastically increase your movement speed after an initial charging period. While Transcended, this ability can reach higher elevations."));
                t.TipStats = GameText.Format("orders.button.move_speed", "speed {0:0.#} m/s", unit.EffectiveMoveSpeed());
                t.TipWarning = cantMove;
                if (cantMove == null && TranscendedMoveSystem.Has(unit))   // hold it for a Transcended Move
                {
                    t.Transcendable = true;
                    t.Hold = MoveHoldProgress;
                    t.Down = () => { moveHoldStart = Time.unscaledTime; moveHoldKey = null; };
                }
                else t.Click = () => S.ChooseMove(unit);
                Filtered(t, unit, MoveTile);
            }
            var dash = swappedSet ? null : OrderInputState.DashOf(unit);
            if (dash != null && !Hidden(unit, dash.Id)) AbilityTile(unit, dash, TopRect(index++), GameInput.DisplayFirst(GameInput.Orders.Dash), followup);
            for (int s = 0; s < slots.Count; s++)   // the guard (Block), then anything had only for now (Overwrite)
            {
                var def = slots[s];
                if (!InTopRow(unit, def) || def.Id == unit.BasicAttackId || !ActionBehaviors.Get(def.BehaviorId).TakesBlockSlot || Hidden(unit, def.Id)) continue;
                AbilityTile(unit, def, TopRect(index++), def == OrderInputState.GuardOf(unit) ? GameInput.DisplayFirst(GameInput.Orders.Block) : SlotKey(s), followup);
            }
            if (!Hidden(unit, FocusTile))
            {
                // Focus (a Makina's Wait): acts on release, or a long Focus if held (UpdateFocusHold).
                var t = frame.Tile();
                t.Rect = TopRect(index++);
                t.Key = GameInput.DisplayFirst(GameInput.Orders.Focus);
                t.Name = unit.IsMakina ? GameText.Get("orders.button.wait", "Wait") : GameText.Get("orders.button.focus", "Focus");
                bool rests = RestsOffStrain(unit);
                t.Detail = rests ? GameText.Format("orders.button.focus_tile_rest", "{0:0.00}s · hold: 0 strain", WaitSeconds)
                                 : GameText.Format("orders.button.focus_tile_hold", "{0:0.00}s · hold: {1:0}s", WaitSeconds, LongFocusSeconds);
                t.Icon = FocusIcon;
                t.Hold = focusHoldStart >= 0f ? FocusHoldProgress : -1f;
                string holdNote = "\n" + (rests
                    ? GameText.Format("orders.button.focus_rest_tip", "Hold the button to Focus until its strain is gone (about {0:0.0}s), which can be stopped from another unit's turn.", sim.RestSeconds(unit))
                    : GameText.Format("orders.button.focus_hold_tip", "Hold the button for a {0:0}s order instead, which can be stopped from another unit's turn.", LongFocusSeconds));
                t.TipTitle = t.Name;
                if (unit.IsMakina)
                {
                    t.TipBody = GameText.Format("orders.button.wait_tip", "Stand still for {0:0.00}s, then ask for orders again. A Makina never enters Clear Mind: its strain only climbs, and it breaks at its maximum.", WaitSeconds) + holdNote;
                    t.TipStats = GameText.Format("orders.button.wait_strain", "+{0:0.#} strain/s", unit.StrainDrift);
                }
                else
                {
                    t.TipBody = GameText.Format("orders.button.focus_tip", "Stand still and focus for {0:0.00}s, then ask for orders again. After {1:0.###}s of focus in a row (back-to-back Focus orders, or hold Space to keep focusing with time running slowly) the unit enters Clear Mind: strain drains fast until it does anything else. A hit restarts the count.",
                        WaitSeconds, sim.FocusDelayOf(unit)) + holdNote;
                    t.TipStats = GameText.Format("orders.button.focus_strain", "sheds {0:0} strain/s in Clear Mind", sim.FocusStrainOf(unit));
                }
                t.Down = () => focusHoldStart = Time.unscaledTime;
                Filtered(t, unit, FocusTile);
            }
            for (int s = 0; s < slots.Count; s++)
            {
                var def = slots[s];
                if (!InTopRow(unit, def) || def.Id == unit.BasicAttackId || ActionBehaviors.Get(def.BehaviorId).TakesBlockSlot || Hidden(unit, def.Id)) continue;
                AbilityTile(unit, def, TopRect(index++), SlotKey(s), followup);
            }

            BuildPassives(unit);

            if (S.Plan.Count > 0)
            {
                frame.Plan = PlanRow();
                frame.Button(frame.PlanButtons, GameText.Format("orders.plan.confirm", "Send ({0})", GameInput.Display(GameInput.Orders.Confirm)), ButtonWidth, () => S.ConfirmPlan());
                frame.Button(frame.PlanButtons, GameText.Format("orders.plan.undo", "Undo ({0})", GameInput.Display(GameInput.Orders.Undo)), ButtonWidth, () => S.Undo());
                frame.Button(frame.PlanButtons, GameText.Get("orders.plan.clear", "Clear"), ButtonWidth, () => S.ClearPlan());
            }

        }

        /// <summary>
        /// A squad unit looked at with Cycle (Tab): what it is doing, and the orders it has queued. One with a plan under way,
        /// or walking or focusing, can be stopped here (for free, while it's a friendly unit's turn): a walk or Focus ends at
        /// once, a plan behind an action under way is dropped and the unit asks for orders when that action is over. One
        /// mid-action with nothing queued has no button: it is only looked at.
        /// </summary>
        private void BuildViewing(Unit unit)
        {
            Marker(unit);
            frame.Panel = true;
            frame.PanelWidth = PanelWidth;
            string reason;
            bool walking = sim.CanCancelMove(unit.Id, out reason);
            bool focusing = unit.Phase == UnitPhase.Recovery && unit.Waiting;
            frame.Header = GameText.Format("orders.viewing.header", "{0}: {1}", unit.DisplayName, Doing(unit));
            frame.HintIsMessage = !string.IsNullOrEmpty(S.Message);
            frame.Hint = frame.HintIsMessage ? S.Message
                : GameText.Format("orders.viewing.hint", "{0}: next unit   {1}: back to {2}", GameInput.Display(GameInput.Orders.CycleUnit), GameInput.Display(GameInput.Orders.Back), Current.DisplayName);
            var queued = sim.Plans.Queued(unit.Id).Select((c, i) => (i + 1) + ". " + OrderInputState.OrderName(c)).ToArray();
            if (queued.Length > 0) frame.Plan = GameText.Format("orders.viewing.queued", "Queued: {0}", string.Join("   ", queued));
            if (!S.CanStopViewed()) return;   // mid-action, nothing queued (or not its turn to be stopped): only looked at
            string label = walking ? GameText.Get("orders.button.cancel_move", "Cancel Move")
                         : focusing ? GameText.Get("orders.button.stop_focus", "Stop Focusing")
                         : GameText.Get("orders.button.cancel_plan", "Cancel Plan");
            frame.Button(frame.Actions, label, ButtonWidth, () => S.StopViewed()).Gold = true;
        }

        /// <summary>What a unit looked at is doing, for its header: walking, focusing, winding up an ability...</summary>
        private static string Doing(Unit u)
        {
            string act = u.ActiveAction != null && u.ActiveAction.Definition != null ? u.ActiveAction.Definition.DisplayName : null;
            switch (u.Phase)
            {
                case UnitPhase.Moving: return GameText.Get("orders.viewing.walking_state", "on the move");
                case UnitPhase.Recovery: return u.Waiting ? GameText.Get("orders.viewing.focusing_state", "focusing") : GameText.Get("orders.viewing.recovering", "recovering");
                case UnitPhase.Windup: return act != null ? GameText.Format("orders.viewing.winding_up", "winding up {0}", act) : GameText.Get("orders.viewing.busy", "busy");
                case UnitPhase.Channeling: return act != null ? GameText.Format("orders.viewing.channeling", "channeling {0}", act) : GameText.Get("orders.viewing.busy", "busy");
                case UnitPhase.Charging: return act != null ? GameText.Format("orders.viewing.charging", "charging {0}", act) : GameText.Get("orders.viewing.busy", "busy");
                case UnitPhase.Stunned: return GameText.Get("orders.viewing.stunned", "stunned");
                case UnitPhase.Ready: return GameText.Get("orders.viewing.ready", "ready");
                default: return GameText.Get("orders.viewing.busy", "busy");
            }
        }

        private string PlanRow() { return GameText.Format("orders.plan.row", "Plan: {0}", string.Join("   ", S.Plan.Select((p, i) => (i + 1) + ". " + p.Label).ToArray())); }

        /// <summary>Mesmerize counter: another rapid strike at the attacker, or stop and give a normal order.</summary>
        private void BuildMesmer(Unit unit)
        {
            frame.Button(frame.Actions, GameText.Format("orders.popup.mesmer_strike", "1  Strike ({0} left)", unit.MesmerStrikesLeft), 220f, () => S.MesmerStrike(unit)).Gold = true;
            frame.Button(frame.Actions, GameText.Get("orders.popup.mesmer_stop", "2  Stop"), 160f, () => S.MesmerStop(unit));
        }

        private string HeldName(Unit unit)
        {
            var held = unit.Grapple != null ? sim.GetUnit(unit.Grapple.TargetId) : null;
            return held != null ? held.DisplayName : "?";
        }

        /// <summary>Holding someone (Subjugate): keep headbutting, throw now, or move while carrying them.</summary>
        private void BuildGrapple(Unit unit)
        {
            bool headbutts = sim.Grapples.HoldHeadbutts(unit);   // Subjugate headbutts; Grasp and Impel just holds
            bool awaiting = sim.Grapples.AwaitingThrow(unit);   // the grab is up: throwing is all that's left
            string holdName = headbutts ? GameText.Get("orders.popup.grapple_headbutt", "Keep headbutting") : GameText.Get("orders.popup.grapple_hold", "Keep holding");
            var hold = frame.Button(frame.Actions, "1  " + holdName, 220f, () => S.GrappleHold(unit), !awaiting);
            hold.Gold = true;
            hold.TipTitle = holdName;
            hold.TipBody = headbutts ? GameText.Get("orders.popup.grapple_headbutt_tip", "Stand and keep hold: headbutt again, then choose again.") : GameText.Get("orders.popup.grapple_hold_tip", "Stand and keep hold a moment, then choose again.");
            var throwDef = sim.Grapples.ThrowActionOf(unit);   // a throw of its own (Impel) goes by its name
            var toss = frame.Button(frame.Actions, "2  " + (throwDef != null && unit.Grapple != null && throwDef != unit.Grapple.Definition ? throwDef.DisplayName : GameText.Get("orders.popup.grapple_throw_button", "Throw")), 170f,
                () => S.GrappleThrow(unit, ThrowAim()));
            toss.TipTitle = GameText.Get("orders.popup.grapple_throw", "Throw now");
            toss.TipBody = GameText.Get("orders.popup.grapple_throw_tip", "Wind up the throw and hurl them toward the cursor (or click the ground to throw that way).");
            var move = frame.Button(frame.Actions, GameText.Get("orders.popup.grapple_move", "F  Move (carrying)"), 200f, () => { S.Mode = Mode.PickMove; S.Message = null; }, !awaiting);
            move.TipTitle = GameText.Get("orders.button.move", "Move");
            move.TipBody = headbutts ? GameText.Get("orders.popup.grapple_move_headbutt_tip", "Walk somewhere, carrying them. You keep headbutting on the way.") : GameText.Get("orders.popup.grapple_move_tip", "Walk somewhere, carrying them.");
        }

        private void BuildPicking()
        {
            if (S.Redirecting) frame.Button(frame.Actions, GameText.Get("orders.popup.redirect_stop", "Stop (Esc)"), 120f, () => S.StopRedirect());
            else if (S.Releasing) frame.Note = GameText.Get("orders.popup.charge_note", "Can't be cancelled. Any unshielded damage breaks the charge. F: walk on charging.");
            else frame.Button(frame.Actions, GameText.Get("orders.button.back", "Back"), 100f, () => S.Back());
            if (S.Plan.Count > 0) frame.Plan = PlanRow();
        }

        // ------------------------------------------------------------------ overlays

        /// <summary>
        /// Transcend feedback: the screen darkens (a violet-tinted veil plus a vignette) as an ability is held, flashes when
        /// the Transcend takes, and stays dark with a banner while the Transcended ability is being aimed.
        /// </summary>
        private void TranscendOverlay()
        {
            float hold = HoldProgress;
            float k = Transcending ? 1f : hold * hold;
            frame.Veil = k;
            frame.Flash = Mathf.Clamp01((transcendFlashUntil - Time.unscaledTime) / 0.3f);
            if (k <= 0f && frame.Flash <= 0f) return;
            var def = Transcending ? S.Selected : holdDef;
            if (def == null) return;
            frame.Banner = Transcending
                ? GameText.Format("orders.popup.transcended", "TRANSCENDED {0}   (+{1:0} strain)", def.DisplayName.ToUpperInvariant(), S.TranscendStrainNow(def))
                : GameText.Format("orders.popup.transcending", "Transcending {0}...", def.DisplayName);
            frame.BannerAlpha = Mathf.Max(k, 0.3f);
        }

        /// <summary>"▼" over the unit giving orders.</summary>
        private void Marker(Unit unit)
        {
            UnitView v;
            Vector2 at;
            if (Context != null && Context.Registry != null && Context.Registry.TryGetValue(unit.Id, out v) && View.WorldToPanel(Cam, v.transform.position + Vector3.up * 3f, out at))
                frame.Marker = at;
        }

        /// <summary>"COMBO" over every target this ability would still catch stunned (dodge 0) when it lands.</summary>
        private void ComboLabels(Unit unit)
        {
            if (Cam == null || Context == null || Context.Registry == null || !IsOffensive(S.Selected)) return;
            var planned = S.PlannedUnit(unit);
            IEnumerable<Unit> candidates = S.Selected.Targeting == TargetType.Position
                ? (hoverOnGround ? sim.UnitsInArea(planned, S.Selected, hoverPoint) : Enumerable.Empty<Unit>())
                : sim.State.Units.Where(o => o.IsAlive && Pickable(unit, o));
            foreach (var other in candidates)
            {
                string reason;
                if (S.Selected.Targeting != TargetType.Position && !S.CanTarget(planned, S.Selected, other, out reason)) continue;
                float? combo = ComboMargin(planned, S.Selected, other);
                UnitView v;
                Vector2 at;
                if (!combo.HasValue || combo.Value < 0f || !Context.Registry.TryGetValue(other.Id, out v)) continue;
                if (View.WorldToPanel(Cam, v.transform.position + Vector3.up * 2.6f, out at)) frame.Combos.Add(at);
            }
        }

        /// <summary>Picking a move: the time it takes (and a Transcended one's strain), over the middle of the way.</summary>
        private void MoveLabel()
        {
            Vector2 at;
            if (moveSeconds < 0f || !View.WorldToPanel(Cam, moveLabelAt + Vector3.up * 0.6f, out at)) return;
            frame.MoveLabel = moveTranscended != null && Current != null
                ? GameText.Format("orders.preview.transcended_move", "Transcended Move {0:0.00}s, {1:+0;-0} {2}", moveSeconds, sim.TranscendedMoves.StrainCostOf(Current), OrderInputState.StrainWord(Current))
                : GameText.Format("orders.preview.walk", "{0:0.00}s walk", moveSeconds);
            frame.MoveLabelAt = at;
        }
    }
}
