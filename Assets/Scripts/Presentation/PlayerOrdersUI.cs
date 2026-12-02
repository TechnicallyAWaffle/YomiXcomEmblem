using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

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
    public class PlayerOrdersUI : PlayerInputProvider
    {
        public BattleContext Context;
        public Camera Camera;
        [Tooltip("Skip the panel and let the placeholder AI give the player team's orders too.")]
        public bool AutoPlay;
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

        // Mesmer: strike again or stop a Mesmerize counter. Grapple: holding someone with Subjugate (keep headbutting, throw,
        // or move carrying them). PickDestination: the point an ability with a DestinationRange sends its target to, after the unit.
        private enum Mode { ChooseAction, PickTarget, PickMove, PickDash, Mesmer, Grapple, PickDestination }
        private Unit destinationFor;   // PickDestination: the unit picked first
        private bool pickingSecond;    // PickDestination, for an ability used on two units (Supersede): the next click picks the other unit, not a point
        private bool releasing;   // PickTarget for a charging ability's release: Space keeps charging, no going back
        private bool redirecting;   // PickTarget for a channel's next target (Soulseeker: DecisionKind.Redirect); Stop or Esc ends it

        /// <summary>One order in the plan being built, plus where it leaves the unit (for planning the next one).</summary>
        private class PlannedOrder
        {
            public UnitCommand Command;
            public string Label;
            public Vector3 EndPosition;
            public List<Vector3> Path;   // moves only
        }

        private readonly List<DecisionRequest> pending = new List<DecisionRequest>();
        private readonly List<PlannedOrder> plan = new List<PlannedOrder>();
        private readonly IUnitAI ai = new AIRouter();   // Auto plays a unit the way its AI profile would
        private readonly List<Vector3> pathScratch = new List<Vector3>();
        private BattleSimulation sim;
        private System.Action onComplete;
        private Mode mode;
        private ActionDefinition selected;
        private bool selectedTranscend;   // 'selected' is being aimed Transcended
        // A held ability button/key that may become a Transcend: what, which key (None = the mouse), since when.
        private ActionDefinition holdDef;
        private KeyCode holdKey;
        private float holdStart, transcendFlashUntil;
        private bool holdFired;
        private string message;
        private Rect panelRect;
        private WorldMarkers markers;
        private Unit hovered;
        private bool hoverOnGround;
        private Vector3 hoverPoint;

        private bool Active { get { return onComplete != null && pending.Count > 0; } }
        private Camera Cam { get { return Camera != null ? Camera : Camera.main; } }
        private Unit Current { get { return Active ? sim.GetUnit(pending[0].UnitId) : null; } }

        private void Awake()
        {
            markers = new WorldMarkers(transform);
            if (GetComponent<UnitPanel>() == null) gameObject.AddComponent<UnitPanel>();   // the ordering unit's health, strain and Etchings
        }

        /// <summary>The unit giving orders now (null when nobody is), and the battle (for UnitPanel).</summary>
        public Unit OrderingUnit { get { return Active ? Current : null; } }
        public BattleSimulation Sim { get { return sim; } }

        public override void RequestDecisions(BattleSimulation sim, IReadOnlyList<DecisionRequest> requests, System.Action onComplete)
        {
            this.sim = sim;
            this.onComplete = onComplete;

            pending.Clear();
            // Dashes are reactions to an attack that just happened: answer those first.
            pending.AddRange(requests.OrderBy(r => r.Kind == DecisionKind.DodgeDash ? 0 : 1));

            if (AutoPlay)
            {
                foreach (var r in pending) AutoDecide(r);
                pending.Clear();
                Finish();
                return;
            }
            BeginCurrent();
        }

        public override void CancelDecisions()
        {
            pending.Clear();
            plan.Clear();
            onComplete = null;
        }

        // ------------------------------------------------------------------ flow

        private void BeginCurrent()
        {
            plan.Clear();
            while (pending.Count > 0)
            {
                var u = sim.GetUnit(pending[0].UnitId);
                if (u != null && u.IsAlive) break;
                pending.RemoveAt(0);
            }
            if (pending.Count == 0) { Finish(); return; }

            var current = sim.GetUnit(pending[0].UnitId);
            releasing = pending[0].Kind == DecisionKind.Charge && current.ActiveAction != null;
            redirecting = pending[0].Kind == DecisionKind.Redirect && current.Channel != null;
            mode = pending[0].Kind == DecisionKind.DodgeDash ? Mode.PickDash : releasing || redirecting ? Mode.PickTarget : current.Grapple != null ? Mode.Grapple
                 : current.MesmerStrikesLeft > 0 ? Mode.Mesmer : Mode.ChooseAction;
            destinationFor = null; pickingSecond = false;
            selected = releasing ? current.ActiveAction.Definition : redirecting ? current.Channel.Action.Definition : null;
            selectedTranscend = false;
            holdDef = null;
            message = pending[0].Reason != null ? GameText.Format("orders.notice.order_failed", "Last order failed: {0}", pending[0].Reason) : null;
            if (FocusOnReadyUnit) FocusCurrent();
        }

        private TacticsCamera Rig { get { if (CameraRig == null) CameraRig = FindFirstObjectByType<TacticsCamera>(); return CameraRig; } }

        private void FocusCurrent()
        {
            var u = Current;
            if (u == null || Rig == null) return;
            // Redirecting Soulseeker's bullet: the camera follows the bullet (the unit it is in), not the shooter.
            // Locked: the player's camera controls wait until the unit is centred.
            if (redirecting && u.Channel != null) { var b = sim.GetUnit(u.Channel.Action.TargetUnitId); Rig.FocusOn(b != null ? b.Position : u.Channel.Action.TargetPos, false, true); return; }
            Rig.FocusOn(u.Position, false, true);   // centred on the unit, the view turned the way the player left it
        }

        private void Next()
        {
            if (pending.Count > 0) pending.RemoveAt(0);
            BeginCurrent();
        }

        private void Finish()
        {
            var cb = onComplete;
            onComplete = null;
            if (cb != null) cb();
        }

        /// <summary>Number row 1-0 picks the matching ability button; F move, Backspace undo, Z re-center.</summary>
        private bool HandleHotkey(Unit unit, KeyCode key)
        {
            if (key == KeyCode.Z) { FocusCurrent(); return true; }
            if (mode == Mode.PickDash) return false;
            if (releasing)
            {
                // A charge can only be released, kept going, or walked on with (F: slowed, charging on until the walk ends).
                if (key == KeyCode.F && mode != Mode.PickMove && !unit.IsRooted && !unit.IsMakina) { mode = Mode.PickMove; message = null; return true; }
                return AbilitySlot(key) >= 0 || key == KeyCode.F;
            }
            if (redirecting) return false;   // pick a target or stop (Esc)
            if (mode == Mode.Mesmer)
            {
                if (key == KeyCode.Alpha1 || key == KeyCode.Keypad1) { MesmerStrike(unit); return true; }
                if (key == KeyCode.Alpha2 || key == KeyCode.Keypad2) { MesmerStop(unit); return true; }
                return false;
            }
            if (unit.Grapple != null)
            {
                // Holding someone: keep headbutting, throw, or move (carrying them). Nothing else.
                bool awaiting = sim.AwaitingThrow(unit);
                if (mode == Mode.Grapple && !awaiting && (key == KeyCode.Alpha1 || key == KeyCode.Keypad1)) { GrappleHold(unit); return true; }
                if (mode == Mode.Grapple && (key == KeyCode.Alpha2 || key == KeyCode.Keypad2)) { GrappleThrow(unit); return true; }
                if (key == KeyCode.F && !awaiting) { mode = Mode.PickMove; selected = null; message = null; return true; }
                return false;
            }

            int slot = AbilitySlot(key);
            var slots = Slots(unit);
            if (slot >= 0 || key == KeyCode.G)
            {
                var def = key == KeyCode.G ? DashOf(unit) : slot < slots.Count ? slots[slot] : null;
                if (def == null) return slot >= 0;
                if (holdDef == def && holdKey == key) return true;   // the key repeating while it is held
                bool usable; string why;
                ActionDetail(unit, def, out usable, out why);
                if (!usable) { message = GameText.Format("orders.notice.cant_use", "{0}: can't use now ({1})", def.DisplayName, why); return true; }
                if (CanTranscendNow(def)) { BeginHold(def, key); return true; }   // acts on release, or Transcends if held
                PressAbility(unit, def);
                return true;
            }
            switch (key)
            {
                case KeyCode.F:
                    if (unit.IsMakina) { message = GameText.Get("orders.notice.makina_cant_move", "A Makina can't move."); return true; }
                    if (plan.Count == 0 && unit.IsRooted) { message = GameText.Get("orders.notice.immobilized", "Can't move: immobilized"); return true; }
                    mode = Mode.PickMove; selected = null; message = null;
                    return true;
                case KeyCode.Backspace:
                    if (plan.Count == 0) return false;
                    plan.RemoveAt(plan.Count - 1);
                    return true;
            }
            return false;
        }

        /// <summary>A quick press of an ability: a highlighted follow-up's own key repeats it on the same target; otherwise
        /// pick a target as usual (switching abilities mid-targeting is fine).</summary>
        private void PressAbility(Unit unit, ActionDefinition def)
        {
            if (def == Followup(unit) && (mode == Mode.ChooseAction || mode == Mode.PickTarget)) { CastFollowup(unit, def); return; }
            mode = Mode.ChooseAction;
            ChooseAction(unit, def);
        }

        /// <summary>The numbered ability buttons: every action but Dash, which has its own key (G).</summary>
        /// <summary>The abilities on the number keys, in order: the basic attack always first (key 1), then the rest as the unit has them. Dash has its own key (G).</summary>
        /// Chain follow-ups (another of its abilities' FollowUps: Fate Encumbers Its Prey, Witness To The End) have no slot of
        /// their own: while one is open it takes its opener's slot (and key), and the slot is framed as a follow-up.
        private static List<ActionDefinition> Slots(Unit unit)
        {
            // Always-on abilities (a Makina's passives) are no buttons: they show when the unit is hovered (BattleHUD).
            var list = unit.Actions.Where(a => a.BehaviorId != "dash" && !a.InnatePassive && !IsChainStage(unit, a)).Select(a => OpenStage(unit, a, 0)).ToList();
            int basic = list.FindIndex(a => a.Id == unit.BasicAttackId);
            if (basic > 0) { var b = list[basic]; list.RemoveAt(basic); list.Insert(0, b); }
            return list;
        }
        /// <summary>Is 'a' a stage another of the unit's abilities opens: its follow-up (ActionDefinition.FollowUps), or a linked
        /// ability usable only that way (LinkedAbilities, RequiresLink)? It shows in its opener's slot, not one of its own.</summary>
        private static bool IsChainStage(Unit unit, ActionDefinition a)
        {
            return unit.Actions.Exists(o => o != null && o != a && ((o.FollowUps != null && o.FollowUps.Contains(a))
                                                                    || (a.RequiresLink && o.LinkedAbilities != null && o.LinkedAbilities.Contains(a))));
        }

        /// <summary>The stages 'a' opens: its follow-ups, and the linked abilities that are usable only through it.</summary>
        private static IEnumerable<ActionDefinition> StagesOf(ActionDefinition a)
        {
            if (a.FollowUps != null) foreach (var f in a.FollowUps) if (f != null) yield return f;
            if (a.LinkedAbilities != null) foreach (var f in a.LinkedAbilities) if (f != null && f != a && f.RequiresLink) yield return f;
        }

        /// <summary>What 'a's slot shows: the furthest stage of its follow-up chain that is open now, else 'a' itself.</summary>
        private static ActionDefinition OpenStage(Unit unit, ActionDefinition a, int depth)
        {
            if (depth > 8) return a;
            foreach (var f in StagesOf(a))
            {
                if (!unit.Actions.Contains(f)) continue;
                var deeper = OpenStage(unit, f, depth + 1);
                if (deeper != f) return deeper;   // a later stage is open
                var req = f.RequiredStatuses();
                if (req.Length > 0 && System.Array.Exists(req, unit.HasStatus)) return f;
                if (f.RequiresLink && unit.LinkedOpen.Contains(f.Id)) return f;   // a linked stage, open now
            }
            return a;
        }

        private static ActionDefinition DashOf(Unit unit) { return unit.Actions.FirstOrDefault(a => a.BehaviorId == "dash"); }

        // ------------------------------------------------------------------ Transcend (hold to)

        /// <summary>Can the unit giving orders Transcend 'def' (its own Transcend, or an Etching's), and for how much?</summary>
        private bool CanTranscendNow(ActionDefinition def) { var u = Current; return u != null ? u.CanTranscend(def) : def.CanTranscend; }
        private float TranscendStrainNow(ActionDefinition def) { var u = Current; return u != null ? u.TranscendStrainOf(def) : def.TranscendStrain; }

        private void BeginHold(ActionDefinition def, KeyCode key)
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
            bool down = holdKey != KeyCode.None ? Input.GetKey(holdKey) : Input.GetMouseButton(0);
            if (!holdFired && HoldProgress >= 1f)
            {
                holdFired = true;
                Transcend(unit, holdDef);
            }
            else if (!down)
            {
                var def = holdDef;
                bool fired = holdFired;
                holdDef = null;
                if (!fired) PressAbility(unit, def);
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
                if (!Input.GetMouseButton(1)) predictionView.End();
                return;
            }
            if (cameraHeld && Rig != null) { Rig.InputEnabled = true; cameraHeld = false; }   // the prediction is over: the camera is the player's again
            if (Suspended || unit == null || !Active || mode != Mode.PickTarget || selected == null) { rightHeldSince = -1f; return; }
            if (Input.GetMouseButtonDown(1)) { rightHeldSince = Time.unscaledTime; rightHeldAt = Input.mousePosition; }
            if (rightHeldSince < 0f) return;
            if (!Input.GetMouseButton(1) || (Input.mousePosition - rightHeldAt).magnitude > 6f) { rightHeldSince = -1f; return; }   // a click, or a camera drag
            if (Time.unscaledTime - rightHeldSince < PredictHoldSeconds) return;
            rightHeldSince = -1f;
            var order = PredictedOrder(unit);
            if (order == null) { message = GameText.Get("orders.notice.predict_aim", "Aim at a target to see a prediction."); return; }
            var p = sim.Predict(order, pending, PredictTailSeconds);
            if (p == null) return;
            if (predictionView == null) predictionView = GetComponent<PredictionView>() ?? gameObject.AddComponent<PredictionView>();
            if (predictionView.Director == null) predictionView.Director = Dir;
            predictionView.Begin(p);
            suppressBack = true;   // this right-click's release ends the prediction, not the aiming
            if (Rig != null && Rig.InputEnabled) { Rig.InputEnabled = false; cameraHeld = true; }
        }

        /// <summary>The order a left-click would give now while aiming 'selected' (the hovered unit, or the point under the
        /// cursor; a charge's release), for a prediction. Null if the cursor isn't on anything it could be given at.</summary>
        private UnitCommand PredictedOrder(Unit unit)
        {
            if (releasing)
                return selected.Targeting == TargetType.Position ? UnitCommand.ReleaseCharge(unit.Id, null, hoverPoint)
                     : hovered != null ? UnitCommand.ReleaseCharge(unit.Id, hovered.Id, hovered.Position) : null;
            switch (selected.Targeting)
            {
                case TargetType.Self:
                case TargetType.None:
                    return UnitCommand.UseAction(unit.Id, selected, unit.Id).Transcended(selectedTranscend);
                case TargetType.Position:
                {
                    if (!hoverOnGround && hovered == null) return null;
                    var at = UnitCommand.UseActionAt(unit.Id, selected, hovered != null ? hovered.Position : hoverPoint).Transcended(selectedTranscend);
                    if (ActionBehaviors.Get(selected.BehaviorId).Rotatable(selected)) at.Facing = PlaceYaw(PlannedPosition(unit), at.TargetPos);
                    return at;
                }
                default:
                    if (hovered == null) return null;
                    string why;
                    return (sim.CanUse(unit, selected, hovered, out why) ? UnitCommand.UseAction(unit.Id, selected, hovered.Id)
                                                                         : UnitCommand.UseActionWhenInRange(unit.Id, selected, hovered.Id)).Transcended(selectedTranscend);
            }
        }

        /// <summary>A Focus order (BattleSimulation.StartWait): the usual short one, or a long one (a held Focus button) that the
        /// stop menu can cut short.</summary>
        private void OrderFocus(Unit unit, bool longFocus = false)
        {
            float seconds = longFocus ? LongFocusSeconds : WaitSeconds;
            AddOrder(UnitCommand.Wait(unit.Id, seconds, longFocus), (unit.IsMakina ? GameText.Format("orders.plan.wait", "Wait {0:0.00}s", seconds) : GameText.Format("orders.plan.focus", "Focus {0:0.00}s", seconds)), PlannedPosition(unit));
        }

        // Holding the Focus button with the mouse: real time it went down (-1: not held). Let go before TranscendHoldSeconds and
        // it is the usual Focus; keep holding and it is a LongFocusSeconds one.
        private float focusHoldStart = -1f;
        private float FocusHoldProgress { get { return focusHoldStart >= 0f ? Mathf.Clamp01((Time.unscaledTime - focusHoldStart) / Mathf.Max(0.05f, TranscendHoldSeconds)) : 0f; } }

        /// <summary>Every frame while the Focus button is held (reads the mouse directly, so a release the GUI never saw counts).</summary>
        private void UpdateFocusHold(Unit unit)
        {
            if (focusHoldStart < 0f) return;
            if (unit == null || !Active || mode != Mode.ChooseAction) { focusHoldStart = -1f; return; }
            if (FocusHoldProgress >= 1f) { focusHoldStart = -1f; OrderFocus(unit, true); }
            else if (!Input.GetMouseButton(0)) { focusHoldStart = -1f; OrderFocus(unit); }
        }

        private void Transcend(Unit unit, ActionDefinition def)
        {
            string why;
            if (plan.Count == 0 && !sim.CanAfford(unit, def, out why, null, true)) { message = GameText.Format("orders.notice.cant_transcend", "Can't Transcend {0}: {1}", def.DisplayName, why); return; }
            transcendFlashUntil = Time.unscaledTime + 0.3f;
            mode = Mode.ChooseAction;
            ChooseAction(unit, def, true);
        }

        /// <summary>
        /// While aiming an ability (targeting mode, nothing queued before it): who would use it, the target under the cursor
        /// (if any) and the sim time it would land if ordered now. The battle timeline draws it as a ghost entry.
        /// </summary>
        public bool TryGetTargetingPreview(out Unit unit, out ActionDefinition def, out Unit target, out float resolveAt)
        {
            unit = Current; def = selected; target = hovered; resolveAt = 0f;
            if (unit == null || def == null || (mode != Mode.PickTarget && mode != Mode.PickDestination) || plan.Count > 0) return false;
            if (mode == Mode.PickDestination) target = destinationFor;
            resolveAt = sim.Now + def.Windup / Mathf.Max(0.01f, unit.EffectiveActionSpeed());
            return true;
        }

        /// <summary>While aiming a move (nothing queued before it) at a reachable point: who and when it would be free to act
        /// again (the walk's end). The battle timeline draws it like an aimed ability.</summary>
        public bool TryGetMovePreview(out Unit unit, out float readyAt)
        {
            unit = Current; readyAt = 0f;
            if (unit == null || mode != Mode.PickMove || plan.Count > 0 || moveSeconds < 0f) return false;
            readyAt = sim.Now + moveSeconds;
            return true;
        }

        /// <summary>
        /// The follow-up Space would re-cast: the unit's last ability, if it is flagged IsFollowup and could be ordered again
        /// right now (affordable, and its last target still valid). Null otherwise. Its button is highlighted meanwhile.
        /// </summary>
        private ActionDefinition Followup(Unit unit)
        {
            if (plan.Count > 0) return null;
            bool usable; string why;
            var recast = sim.RecastOrder(unit);   // Incessant: the ability just used, again on the same target
            if (recast != null) { ActionDetail(unit, recast.Action, out usable, out why); if (usable) return recast.Action; }
            var def = string.IsNullOrEmpty(unit.LastActionId) ? null : unit.Actions.FirstOrDefault(a => a.Id == unit.LastActionId && a.IsFollowup);
            if (def != null) { ActionDetail(unit, def, out usable, out why); if (!usable) def = null; }
            if (def == null)
            {
                // Nothing to re-cast: a follow-up that is open by itself (Baneful Domain, its zone up).
                foreach (var a in unit.Actions)
                {
                    if (a == null || !FollowupOpen(unit, a)) continue;
                    ActionDetail(unit, a, out usable, out why);
                    if (usable) return a;
                }
                return null;
            }
            if (TargetsUnit(def) && !ActionBehaviors.Get(def.BehaviorId).FollowupRetargets(def))
            {
                var t = sim.GetUnit(unit.LastActionTargetId);
                if (t == null || !t.IsAlive || !sim.IsTargetableBy(t, unit) || !sim.HasSightOf(unit, def, t)) return null;
            }
            // A chain's window has run out: the ability is fresh again (aimed anew), not a follow-up.
            if (!ActionBehaviors.Get(def.BehaviorId).FollowupStillOpen(sim, unit, def, unit.LastActionTargetId)) return null;
            return def;
        }

        /// <summary>Is this point-aimed ability's follow-up open right now (ActionBehavior.FollowupOpen): no aiming needed?</summary>
        private bool FollowupOpen(Unit unit, ActionDefinition def)
        {
            return def != null && def.Targeting == TargetType.Position && ActionBehaviors.Get(def.BehaviorId).FollowupOpen(sim, unit, def);
        }

        /// <summary>Aimed at a unit (an enemy, an ally, or either), rather than a point or the user.</summary>
        private static bool TargetsUnit(ActionDefinition def)
        {
            return def.Targeting == TargetType.Enemy || def.Targeting == TargetType.Ally || def.Targeting == TargetType.AnyUnit;
        }

        private void CastFollowup(Unit unit, ActionDefinition def)
        {
            mode = Mode.ChooseAction;
            selected = null;
            var recast = sim.RecastOrder(unit);
            if (recast != null && recast.Action == def) { AddOrder(recast, GameText.Format("orders.plan.recast", "{0} (recast)", def.DisplayName), PlannedPosition(unit)); return; }   // Incessant: no aiming
            if (FollowupOpen(unit, def) || ActionBehaviors.Get(def.BehaviorId).FollowupRetargets(def)) ChooseAction(unit, def);   // a fresh target each time (Scepter)
            else if (TargetsUnit(def) && !ActionBehaviors.Get(def.BehaviorId).PicksDestination(sim, PlannedUnit(unit), def) && !ActionBehaviors.Get(def.BehaviorId).PicksSecondUnit(def))
                TryAddAction(unit, def, sim.GetUnit(unit.LastActionTargetId));
            else if (def.Targeting == TargetType.Position) AddOrder(UnitCommand.UseActionAt(unit.Id, def, unit.LastActionPos), GameText.Format("orders.plan.point", "{0} (point)", def.DisplayName), PlannedPosition(unit));
            else ChooseAction(unit, def);
        }

        /// <summary>0-based ability slot for the number row (and keypad): 1..9, 0 for the tenth, then -, =, [, ] and \. -1 if none.</summary>
        private static int AbilitySlot(KeyCode key)
        {
            if (key >= KeyCode.Alpha1 && key <= KeyCode.Alpha9) return key - KeyCode.Alpha1;
            if (key == KeyCode.Alpha0) return 9;
            if (key == KeyCode.Minus) return 10;
            if (key == KeyCode.Equals) return 11;
            if (key == KeyCode.LeftBracket) return 12;
            if (key == KeyCode.RightBracket) return 13;
            if (key == KeyCode.Backslash) return 14;
            if (key >= KeyCode.Keypad1 && key <= KeyCode.Keypad9) return key - KeyCode.Keypad1;
            if (key == KeyCode.Keypad0) return 9;
            return -1;
        }

        private static string SlotKey(int slot) { return slot < 9 ? (slot + 1).ToString() : slot == 9 ? "0" : slot == 10 ? "-" : slot == 11 ? "=" : slot == 12 ? "[" : slot == 13 ? "]" : slot == 14 ? "\\" : null; }

        private static string FollowupKeyName(Unit unit, ActionDefinition def)
        {
            if (def.BehaviorId == "dash") return "G";
            int slot = Slots(unit).IndexOf(def);
            string key = slot >= 0 ? SlotKey(slot) : null;
            return key ?? def.DisplayName;
        }

        private void Back()
        {
            if (redirecting) { StopRedirect(); return; }
            if (releasing && mode == Mode.PickMove) { mode = Mode.PickTarget; message = null; return; }   // back to releasing it
            if (releasing || mode == Mode.Mesmer || mode == Mode.Grapple) return;   // charges can't be cancelled; a counter or a hold has its own buttons
            if (mode == Mode.PickMove && Current != null && Current.Grapple != null) { mode = Mode.Grapple; message = null; return; }
            if (mode == Mode.PickDestination) { mode = Mode.PickTarget; destinationFor = null; pickingSecond = false; message = null; return; }
            if (mode == Mode.PickTarget || mode == Mode.PickMove) { mode = Mode.ChooseAction; selected = null; selectedTranscend = false; message = null; }
        }

        /// <summary>
        /// Adds an order to the plan. A move with Shift held is a waypoint: the plan waits for more (still picking a move). Anything
        /// else sends the plan right away (the waypoints first).
        /// </summary>
        private void AddOrder(UnitCommand cmd, string label, Vector3 endPosition, List<Vector3> path = null)
        {
            if (cmd.Transcend) label = GameText.Format("orders.plan.transcended", "Transcended {0}", label);
            plan.Add(new PlannedOrder { Command = cmd, Label = label, EndPosition = endPosition, Path = path });
            selected = null;
            selectedTranscend = false;
            message = null;
            // Either source: orders also come from Update (a released Transcend hold), where Event.current isn't this frame's.
            bool shift = (Event.current != null && Event.current.shift) || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool waypoint = shift && cmd.Type == CommandType.Move && (Current == null || Current.Grapple == null);   // holding someone: one order at a time
            mode = waypoint ? Mode.PickMove : Mode.ChooseAction;
            if (!waypoint) ConfirmPlan();
        }

        /// <summary>Send the plan: back-to-back moves go as one walk through their points (UnitCommand.MoveVia).</summary>
        private void ConfirmPlan()
        {
            var points = new List<Vector3>();
            for (int i = 0; i < plan.Count; i++)
            {
                var cmd = plan[i].Command;
                if (cmd.Type == CommandType.Move && i + 1 < plan.Count && plan[i + 1].Command.Type == CommandType.Move) { points.Add(cmd.TargetPos); continue; }
                if (cmd.Type == CommandType.Move && points.Count > 0) { sim.SubmitCommand(UnitCommand.MoveVia(cmd.UnitId, points, cmd.TargetPos)); points.Clear(); continue; }
                sim.SubmitCommand(cmd);
            }
            Next();
        }

        private void AutoDecide(DecisionRequest r)
        {
            var unit = sim.GetUnit(r.UnitId);
            if (unit == null || !unit.IsAlive) return;
            if (r.Kind == DecisionKind.DodgeDash)
            {
                sim.SubmitDodgeDash(unit.Id, sim.DodgeDirection(unit, r));
            }
            else if (r.Kind == DecisionKind.Redirect) sim.SubmitCommand(sim.AutoRedirect(unit));
            else sim.SubmitCommand(ai.Decide(sim, unit));
        }

        // ------------------------------------------------------------------ planning from the end of the plan

        private Vector3 PlannedPosition(Unit unit) { return plan.Count > 0 ? plan[plan.Count - 1].EndPosition : unit.Position; }

        /// <summary>The unit as it will stand once the current plan has played out (position only), for range/LOS checks.</summary>
        private Unit PlannedUnit(Unit unit)
        {
            if (plan.Count == 0) return unit;
            var u = unit.Snapshot();   // same Id, so visibility still ignores the real unit's own body
            u.Position = PlannedPosition(unit);
            u.Statuses = unit.Statuses;
            u.CooldownReadyAt = unit.CooldownReadyAt;
            return u;
        }

        /// <summary>CanUse for the aimed ability, Transcended if that is how it is being aimed.</summary>
        private bool CanTarget(Unit planned, ActionDefinition def, Unit target, out string reason)
        {
            reason = null;
            if (target == null || !target.IsAlive) { reason = "no target"; return false; }
            if (def.Targeting == TargetType.Enemy && target.Team == planned.Team) { reason = "not an enemy"; return false; }
            if (def.Targeting == TargetType.Ally && !BattleSimulation.AllyTargetable(planned, target)) { reason = "not an ally"; return false; }
            // Cost/cooldown of a later queued order are only known when it starts; the sim re-checks then.
            bool ok = sim.CanUse(planned, def, target, out reason, plan.Count == 0, def == selected && selectedTranscend);
            // Ranged abilities only pick targets the unit can see (from where the plan leaves it), out-of-range ones too: no
            // queueing a shot at a target behind a wall. Melee can still chase around it.
            if (def.IsRanged && (ok || reason == "out of range") && !sim.HasSightOf(planned, def, target)) { reason = "no line of sight"; return false; }
            return ok;
        }

        /// <summary>Order 'def' now (self/untargeted) or start aiming it; 'transcend' picks its Transcended version.</summary>
        private void ChooseAction(Unit unit, ActionDefinition def, bool transcend = false)
        {
            message = null;
            transcend &= CanTranscendNow(def);
            var planned = PlannedUnit(unit);
            if (def.IsCharge)
            {
                // Charges start at once; the target is picked when it is released.
                AddOrder(UnitCommand.UseAction(unit.Id, def).Transcended(transcend), GameText.Format("orders.plan.charge", "{0} (charge)", def.DisplayName), planned.Position);
                return;
            }
            if (FollowupOpen(unit, def))
            {
                // Its follow-up is open (Baneful Domain, its zone up): no aiming, it goes straight in.
                AddOrder(UnitCommand.UseActionAt(unit.Id, def, ActionBehaviors.Get(def.BehaviorId).FollowupPoint(sim, unit, def, planned.Position)).Transcended(transcend), GameText.Format("orders.plan.followup", "{0} (follow-up)", def.DisplayName), planned.Position);
                return;
            }
            switch (def.Targeting)
            {
                case TargetType.Self:
                    selected = def; selectedTranscend = transcend;   // so CanTarget prices the Transcend in
                    TryAddAction(unit, def, unit, transcend);
                    if (mode == Mode.ChooseAction) { selected = null; selectedTranscend = false; }
                    break;
                case TargetType.None:
                    AddOrder(UnitCommand.UseAction(unit.Id, def).Transcended(transcend), def.DisplayName, planned.Position);
                    break;
                default:
                    selected = def;
                    selectedTranscend = transcend;
                    mode = Mode.PickTarget;
                    placeYaw = float.NaN;   // a wall starts across the line to the cursor (hold R to turn it)
                    if (ActionBehaviors.Get(def.BehaviorId).Rotatable(def)) message = GameText.Get("orders.notice.rotate", "Hold R to turn it.");
                    break;
            }
        }

        private void TryAddAction(Unit unit, ActionDefinition def, Unit target, bool transcend = false)
        {
            var planned = PlannedUnit(unit);
            string reason;
            string label = target.Id == unit.Id ? def.DisplayName : def.DisplayName + " > " + target.DisplayName;
            if (!CanTarget(planned, def, target, out reason))
            {
                // Out of reach is fine. Melee: the unit chases the target and strikes once in range. Ranged: it is queued and fires
                // when the target is in range, while the unit stays free to move or wait.
                if (reason != "out of range") { message = CantMessage(reason); return; }
                bool chase = !def.IsRanged;
                AddOrder(UnitCommand.UseActionWhenInRange(unit.Id, def, target.Id).Transcended(transcend), (chase ? GameText.Format("orders.plan.chase", "{0} (chase)", label) : GameText.Format("orders.plan.queued", "{0} (queued)", label)), chase ? target.Position : planned.Position);
                return;
            }
            AddOrder(UnitCommand.UseActionWhenInRange(unit.Id, def, target.Id).Transcended(transcend), label, planned.Position);
        }

        // ------------------------------------------------------------------ world picking

        private Unit UnitUnder(RaycastHit hit)
        {
            var view = hit.collider != null ? hit.collider.GetComponentInParent<UnitView>() : null;
            return view != null ? sim.GetUnit(view.UnitId) : null;
        }

        /// <summary>End a redirectable channel (Soulseeker) where it is.</summary>
        private void StopRedirect()
        {
            if (Current == null) return;
            sim.SubmitCommand(UnitCommand.Redirect(Current.Id, null));
            Next();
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
            if (mode == Mode.PickDestination && pickingSecond) return destinationFor == null || other.Id != destinationFor.Id;   // the second unit: anyone but the first
            if (mode == Mode.PickDestination) return false;   // a destination is ground: see through everyone
            if (mode != Mode.PickTarget || selected == null) return true;
            if (redirecting) return other.Team != unit.Team;
            if (selected.Targeting == TargetType.Enemy) return other.Team != unit.Team;
            if (selected.Targeting == TargetType.Ally) return BattleSimulation.AllyTargetable(unit, other) && !(selected.CannotTargetSelf && other.Id == unit.Id);
            if (selected.Targeting == TargetType.AnyUnit) return !(selected.CannotTargetSelf && other.Id == unit.Id);
            if (AimingPoint) return other.Team != unit.Team;   // aim through your own side at the enemy behind
            return true;
        }

        /// <summary>Picking the point for a point-targeted ability (not Dash, which goes wherever the ground is).</summary>
        private bool AimingPoint
        {
            get { return mode == Mode.PickTarget && selected != null && selected.Targeting == TargetType.Position && selected.BehaviorId != "dash"; }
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
            if (selected.Shape == AreaShape.Line)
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

        private void HandleWorldClick(Unit unit, Vector2 screenPos)
        {
            RaycastHit hit;
            Unit clickedUnit;
            if (!PickWorld(unit, screenPos, out hit, out clickedUnit)) return;
            Vector3 from = PlannedPosition(unit);

            switch (mode)
            {
                case Mode.PickTarget:
                    if (redirecting)
                    {
                        if (clickedUnit == null) return;
                        string cant;
                        if (!sim.CanRedirect(unit, clickedUnit, out cant)) { message = GameText.Format("orders.notice.cant", "Can't: {0}", cant); return; }
                        sim.SubmitCommand(UnitCommand.Redirect(unit.Id, clickedUnit.Id));
                        Next();
                        return;
                    }
                    if (releasing)
                    {
                        if (selected.Targeting == TargetType.Position) sim.SubmitCommand(UnitCommand.ReleaseCharge(unit.Id, null, AimPoint(unit, screenPos, hit, clickedUnit)));
                        else if (clickedUnit != null)
                        {
                            if (!sim.HasSightOf(unit, selected, clickedUnit)) { message = GameText.Get("orders.notice.no_sight", "Can't: no line of sight"); return; }
                            sim.SubmitCommand(UnitCommand.ReleaseCharge(unit.Id, clickedUnit.Id, clickedUnit.Position));
                        }
                        else return;
                        Next();
                        return;
                    }
                    if (selected.Targeting == TargetType.Position)
                    {
                        bool dash = selected.BehaviorId == "dash";
                        Vector3 point = dash ? Floor(hit) : AimPoint(unit, screenPos, hit, clickedUnit);
                        if (selected.Shape != AreaShape.Line && selected.Shape != AreaShape.Cone && Vector3.Distance(from, point) > sim.ReachNow(unit, selected)) { message = GameText.Get("orders.notice.out_of_range", "Out of range."); return; }
                        var at = UnitCommand.UseActionAt(unit.Id, selected, point).Transcended(selectedTranscend);
                        if (ActionBehaviors.Get(selected.BehaviorId).Rotatable(selected)) at.Facing = PlaceYaw(from, point);   // Obstruction: as the preview showed it
                        AddOrder(at, (dash ? selected.DisplayName : GameText.Format("orders.plan.point", "{0} (point)", selected.DisplayName)),
                            dash ? sim.DashDestination(PlannedUnit(unit), point, selectedTranscend) : from);
                    }
                    else if (clickedUnit != null && ActionBehaviors.Get(selected.BehaviorId).PicksSecondUnit(selected)) { BeginDestination(unit, clickedUnit); pickingSecond = mode == Mode.PickDestination; }
                    else if (clickedUnit != null && ActionBehaviors.Get(selected.BehaviorId).PicksDestination(sim, PlannedUnit(unit), selected)) { pickingSecond = false; BeginDestination(unit, clickedUnit); }
                    else if (clickedUnit != null) TryAddAction(unit, selected, clickedUnit, selectedTranscend);
                    break;

                case Mode.PickDestination:
                {
                    var who = destinationFor;
                    if (who == null || !who.IsAlive) { mode = Mode.PickTarget; destinationFor = null; pickingSecond = false; return; }
                    if (pickingSecond)
                    {
                        // The other unit of the pair (Supersede).
                        if (clickedUnit == null || clickedUnit.Id == who.Id) { message = GameText.Get("orders.notice.click_second", "Click the second unit."); return; }
                        var two = UnitCommand.UseActionOnTwo(unit.Id, selected, who.Id, clickedUnit.Id).Transcended(selectedTranscend);
                        string why;
                        if (!ActionBehaviors.Get(selected.BehaviorId).CanStart(sim, PlannedUnit(unit), two, out why)) { message = GameText.Format("orders.notice.cant", "Can't: {0}", why); return; }
                        destinationFor = null; pickingSecond = false;
                        AddOrder(two, GameText.Format("orders.plan.pair", "{0} > {1} and {2}", selected.DisplayName, who.DisplayName, clickedUnit.DisplayName), from);
                        break;
                    }
                    Vector3 point = DestinationPoint(hit);
                    if (FlatDistance(who.Position, point) > selected.DestinationRange) { message = GameText.Format("orders.notice.too_far", "Too far: pick a point within {0:0}m of {1}.", selected.DestinationRange, who.DisplayName); return; }
                    string label = GameText.Format("orders.plan.on", "{0} > {1}", selected.DisplayName, who.Id == unit.Id ? GameText.Get("orders.plan.self", "self") : who.DisplayName);
                    destinationFor = null;
                    AddOrder(UnitCommand.UseActionOn(unit.Id, selected, who.Id, point).Transcended(selectedTranscend), label, who.Id == unit.Id ? point : from);
                    break;
                }

                case Mode.PickMove:
                {
                    if (clickedUnit != null) { message = GameText.Get("orders.notice.click_ground", "Click open ground."); return; }
                    var path = new List<Vector3>();
                    Vector3 to = Floor(hit);   // the exact point: under a floating platform, that ground; on it, its top
                    if (!sim.PlanPath(unit, from, sim.FreeSpotNear(unit, to, from, true), path)) { message = GameText.Get("orders.notice.cant_get_there", "Can't get there."); return; }
                    if (releasing) { sim.SubmitCommand(UnitCommand.MoveTo(unit.Id, to)); Next(); return; }   // walking on charging: one walk, sent now
                    AddOrder(UnitCommand.MoveTo(unit.Id, to), GameText.Get("orders.plan.move", "Move"), path[path.Count - 1], path);
                    break;
                }

                case Mode.PickDash:
                    // A dodge is a dash out of the attack's way: it has to go somewhere (no dodging in place).
                    if (clickedUnit != null && clickedUnit.Id == unit.Id) { message = GameText.Get("orders.notice.dodge_somewhere", "Pick a spot to dash to: a dodge has to get out of the way."); return; }
                    sim.SubmitDodgeDashTo(unit.Id, Floor(hit));
                    Next();
                    break;

                case Mode.Grapple:
                    // Holding someone: a click throws them that way.
                    if (unit.Grapple == null) return;
                    sim.SubmitCommand(UnitCommand.ReleaseGrapple(unit.Id, clickedUnit != null ? clickedUnit.Position : hit.point));
                    Next();
                    break;
            }
        }

        /// <summary>An ability that sends its target somewhere (DestinationRange): the unit is picked, now the point.</summary>
        private void BeginDestination(Unit unit, Unit target)
        {
            string reason;
            if (!CanTarget(PlannedUnit(unit), selected, target, out reason) && reason != "out of range")
            {
                message = CantMessage(reason);
                return;
            }
            destinationFor = target;
            mode = Mode.PickDestination;
            message = null;
        }

        /// <summary>The ground the cursor's hit is on, on the floor nearest the hit (TerrainMap.NearestFloor): the ground under a
        /// floating platform where the hit is that ground, the platform's top where it is the platform.</summary>
        private Vector3 Floor(RaycastHit hit) { return sim.Terrain.NearestFloor(hit.point - hit.normal * 0.05f); }

        /// <summary>The walkable point under the cursor for a destination (a cliff face counts as the top of its block).</summary>
        private Vector3 DestinationPoint(RaycastHit hit)
        {
            return sim.WalkablePointNear(sim.Terrain.NearestFloor(hit.point - hit.normal * 0.05f));   // under a floating platform: that ground
        }

        private static float FlatDistance(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

        private void GrappleHold(Unit unit) { sim.SubmitCommand(UnitCommand.HoldGrapple(unit.Id)); Next(); }
        /// <summary>Throw now: toward the point under the cursor if there is one, else the way the unit faces.</summary>
        private void GrappleThrow(Unit unit)
        {
            Vector3? at = ThrowAim();
            sim.SubmitCommand(at.HasValue ? UnitCommand.ReleaseGrapple(unit.Id, at.Value) : UnitCommand.ReleaseGrapple(unit.Id));
            Next();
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
            return sim.GrappleFacing(unit);
        }

        /// <summary>
        /// Combo timing: seconds the target stays stunned after this ability would land (negative = the stun wears off
        /// that long before). Null when the target isn't stunned, the ability isn't offensive, or the timing isn't known
        /// (an order queued behind others starts at an unknown time).
        /// </summary>
        private float? ComboMargin(Unit planned, ActionDefinition def, Unit target)
        {
            if (plan.Count > 0 || target == null || target.Phase != UnitPhase.Stunned || !IsOffensive(def)) return null;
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
            if (!CanTarget(planned, def, target, out reason))
                return reason == "out of range"
                    ? (def.IsRanged
                        ? GameText.Format("orders.preview.queue", "{0}: out of range\nClick to queue it: fires once in range while you keep moving (up to {1:0}s)", target.DisplayName, sim.MaxRangeWait)
                        : GameText.Format("orders.preview.chase", "{0}: out of reach\nClick to chase: walks at them and strikes once in range", target.DisplayName))
                    : target.DisplayName + ": " + reason;
            if (def.Targeting != TargetType.Enemy) return target.DisplayName;

            float exposure = (def.IsRanged && !def.PiercesTerrain) ? sim.Visibility.GetExposure(planned, target, false) : 1f;
            float height = sim.HeightAccuracyBonus(planned, target, def);
            float bonus = height;
            bonus += ActionBehaviors.Get(def.BehaviorId).PreviewAccuracyBonus(def, def == selected && selectedTranscend);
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

        private PlaybackDirector Dir { get { if (Director == null) Director = FindFirstObjectByType<PlaybackDirector>(); return Director; } }

        private void UpdateHoldWait()
        {
            if (!Input.GetKey(KeyCode.Space)) { if (holding) EndHoldWait(); holdBlocked = false; return; }
            // Another unit came up for orders mid-hold: stop, and wait for Space to be let go and pressed again.
            if (holding && Active && Current != null && !holdUnits.Contains(Current.Id))
            {
                EndHoldWait();
                holdBlocked = true;
                message = GameText.Format("orders.notice.focus_stopped", "Stopped focusing: {0} is ready. Release and hold Space again to keep focusing.", Current.DisplayName);
            }
            if (holdBlocked) return;
            // A charging unit keeps charging for as long as Space is held.
            if (Active && releasing && Current != null)
            {
                if (!holding) StartHoldWait();
                holdUnits.Add(Current.Id);
                sim.SubmitCommand(UnitCommand.ContinueCharge(Current.Id, HoldWaitStep));
                Next();
                return;
            }
            bool canWait = Active && mode == Mode.ChooseAction && plan.Count == 0 && Current != null;
            if (Input.GetKeyDown(KeyCode.Space) && canWait)
            {
                holdUnits.Add(Current.Id);
                if (!holding) StartHoldWait();
            }
            if (holding && canWait && holdUnits.Contains(Current.Id))
            {
                sim.SubmitCommand(UnitCommand.Wait(Current.Id, HoldWaitStep));
                Next();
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
            if (mode != Mode.PickTarget || selected == null || redirecting || releasing || !BattleSimulation.CanFreeAim(selected) || Current == null) return false;
            // And one that would take the order now: affordable (its required status too) and fine with no target yet.
            var u = PlannedUnit(Current);
            string why;
            if (plan.Count == 0 && !sim.CanAfford(u, selected, out why, null, selectedTranscend)) return false;
            return ActionBehaviors.Get(selected.BehaviorId).CanStart(sim, u, UnitCommand.UseActionToward(u.Id, selected, u.Position + Vector3.forward), out why);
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
            if (!Input.GetMouseButton(0))
            {
                aimHoldStart = -1f;
                if (held < FreeAimSeconds) HandleWorldClick(unit, aimHoldScreen);
                return;
            }
            if (held < FreeAimSeconds) return;
            aimHoldStart = -1f;
            Vector3 from = PlannedPosition(unit);
            Vector3 d = hoverPoint - from; d.y = 0f;
            if (d.sqrMagnitude < 0.04f) { message = GameText.Get("orders.notice.hold_away", "Hold toward a direction away from the unit."); return; }
            Vector3 toward = from + d.normalized * Mathf.Max(1f, sim.ReachNow(unit, selected));
            AddOrder(UnitCommand.UseActionToward(unit.Id, selected, toward).Transcended(selectedTranscend), GameText.Format("orders.plan.aimed", "{0} (aimed)", selected.DisplayName), from);
        }

        /// <summary>The free-aim cone toward the cursor, filling as the button is held; the unit it would take now is lit.</summary>
        private void DrawFreeAimCone(Unit unit, Vector3 from)
        {
            Vector3 d = hoverPoint - from; d.y = 0f;
            if (d.sqrMagnitude < 1e-4f) return;
            d.Normalize();
            float range = sim.ReachNow(unit, selected), k = Mathf.Clamp01((Time.unscaledTime - aimHoldStart) / Mathf.Max(0.05f, FreeAimSeconds));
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
            var t = sim.FreeAimTarget(PlannedUnit(unit), selected, from + d * range);
            if (t != null) { markers.Circle(t.Position, t.BodyRadius + 0.3f, ValidTargetColor, 0.08f); Highlight(t, ValidTargetColor); }
        }

        /// <summary>The player is aiming an order (a target, a point, a move): anything but the ability list is up.</summary>
        public bool Aiming { get { return Active && mode != Mode.ChooseAction; } }

        private bool Transcending { get { return Active && (mode == Mode.PickTarget || mode == Mode.PickDestination) && selected != null && selectedTranscend; } }

        // The hovered move's walking time (-1 = none) and where along the route its label goes (refreshed every Update).
        private float moveSeconds = -1f;
        private Vector3 moveLabelAt;

        private void UpdateHover()
        {
            hovered = null;
            hoverOnGround = false;
            RaycastHit hit;
            if (!PickWorld(Current, Input.mousePosition, out hit, out hovered)) return;
            hoverOnGround = hovered == null;
            hoverPoint = Floor(hit);   // the floor under the cursor (the ground under a floating platform, or its top)
            if (AimingPoint)
            {
                hoverPoint = AimPoint(Current, Input.mousePosition, hit, hovered);   // an enemy under the cursor is aimed at, not blocking the preview
                hoverOnGround = true;
            }
            if (mode == Mode.PickDestination) hoverPoint = DestinationPoint(hit);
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
            float range = def.BehaviorId == "dash" ? sim.DashReach(PlannedUnit(unit)) : sim.ReachNow(unit, def);
            if (range > 0f && def.Shape != AreaShape.Line) RangeRing(from, range, null, false, RangeColor, 0.06f);
            float radius = unit.ActionStat(def, ActionStat.AreaRadius);
            if (radius > 0f && ActionBehaviors.Get(def.BehaviorId).AreaAroundUser(def)) markers.Circle(from, radius, AreaPreviewColor, 0.07f, 96);
        }

        private void DrawMarkers(Unit unit)
        {
            Vector3 from = PlannedPosition(unit);
            markers.Circle(unit.Position, unit.BodyRadius + 0.35f, SelectionColor, 0.07f);

            // The plan so far: routes for queued moves and a ring where the unit will end up.
            foreach (var p in plan) if (p.Path != null) markers.Polyline(sim.Terrain.Drape(p.Path), PlanColor);
            if (plan.Count > 0) markers.Circle(from, unit.BodyRadius + 0.2f, PlanColor, 0.05f);
            // Enemies already picked as targets in the plan stay lit.
            foreach (var p in plan)
            {
                var t = p.Command.TargetUnitId != null && p.Command.TargetUnitId != unit.Id ? sim.GetUnit(p.Command.TargetUnitId) : null;
                if (t != null && t.IsAlive) Highlight(t, PlanColor);
            }

            switch (mode)
            {
                case Mode.ChooseAction:
                    DrawHoveredReach(unit, from);   // only for an ability with no aiming, while its button is hovered: the rest show once picked
                    break;

                case Mode.PickTarget:
                {
                    if (aimHoldStart >= 0f) { DrawFreeAimCone(unit, from); break; }   // holding to aim freely: the cone, filling
                    Color aim = selectedTranscend ? TranscendColor : SelectionColor;
                    if (selected.BehaviorId == "dash")
                    {
                        // Dash: its reach, and where it would land from where the unit will be.
                        var dasher = PlannedUnit(unit);
                        Vector3? dashAt = hoverOnGround ? hoverPoint : (Vector3?)null;
                        if (selectedTranscend) RangeRing(from, sim.DashReach(dasher), dashAt, true, RangeColor, 0.03f);   // the plain reach, for comparison
                        RangeRing(from, sim.DashReach(dasher, selectedTranscend), dashAt, true, selectedTranscend ? TranscendColor : RangeColor, 0.05f);
                        if (hoverOnGround)
                        {
                            Vector3 to = sim.DashDestination(dasher, hoverPoint, selectedTranscend);
                            markers.Segment(from, to, aim, 0.08f);
                            markers.Circle(to, unit.BodyRadius, aim, 0.05f);
                        }
                        break;
                    }
                    if (redirecting) { DrawRedirectMarkers(unit); break; }
                    // Reach is measured in 3D, so the ring follows the height of whatever is being aimed at (see RangeRing).
                    Vector3? aimedAt = selected.Targeting == TargetType.Position ? (hoverOnGround ? hoverPoint : (Vector3?)null) : hovered != null ? hovered.Position : hoverOnGround ? hoverPoint : (Vector3?)null;
                    if (selected.Shape != AreaShape.Line) RangeRing(from, sim.ReachNow(unit, selected), aimedAt, false, selectedTranscend ? TranscendColor : RangeColor, 0.06f);
                    if (selected.Targeting == TargetType.Position)
                    {
                        DrawGatherRing(unit, from);
                        if (hoverOnGround) DrawAreaPreview(unit, from);
                        break;
                    }
                    var planned = PlannedUnit(unit);
                    foreach (var other in sim.State.Units)
                    {
                        if (!other.IsAlive) continue;
                        if (selected.Targeting == TargetType.Enemy && other.Team == unit.Team) continue;
                        if (selected.Targeting == TargetType.Ally && !BattleSimulation.AllyTargetable(unit, other)) continue;
                        if (selected.CannotTargetSelf && other.Id == unit.Id) continue;
                        string reason;
                        bool ok = CanTarget(planned, selected, other, out reason);
                        bool hold = !ok && reason == "out of range";
                        bool isHovered = hovered != null && hovered.Id == other.Id;
                        markers.Circle(other.Position, other.BodyRadius + 0.3f, ok ? ValidTargetColor : hold ? HoldColor : InvalidTargetColor, isHovered ? 0.12f : 0.05f);
                        if (isHovered && hold) markers.Segment(from, other.Position, HoldColor, 0.03f);
                        float? combo = ok ? ComboMargin(planned, selected, other) : null;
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
                    var who = destinationFor;
                    if (who == null) break;
                    Color aim = selectedTranscend ? TranscendColor : SelectionColor;
                    if (pickingSecond)
                    {
                        // The first unit is picked: the ability's reach again, and a line to whoever is under the cursor.
                        RangeRing(from, sim.ReachNow(unit, selected), hovered != null ? hovered.Position : (Vector3?)null, false, RangeColor, 0.06f);
                        markers.Circle(who.Position, who.BodyRadius + 0.3f, ValidTargetColor, 0.1f);
                        Highlight(who, ValidTargetColor, true);
                        if (hovered != null && hovered.Id != who.Id)
                        {
                            markers.Segment(who.Position, hovered.Position, aim, 0.06f);
                            markers.Circle(hovered.Position, hovered.BodyRadius + 0.3f, aim, 0.1f);
                        }
                        break;
                    }
                    RangeRing(who.Position, selected.DestinationRange, hoverOnGround ? hoverPoint : (Vector3?)null, true, RangeColor, 0.05f);
                    markers.Circle(who.Position, who.BodyRadius + 0.3f, ValidTargetColor, 0.1f);
                    Highlight(who, ValidTargetColor, true);
                    if (!hoverOnGround) break;
                    bool ok = FlatDistance(who.Position, hoverPoint) <= selected.DestinationRange;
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
                    // It swings round to the side it is thrown toward (the cursor), then flies GrappleThrowDistance that way.
                    Vector3 dir = ThrowDirection(unit);
                    Vector3 throwFrom = unit.Position + dir * BattleSimulation.CarryOffset(unit, held);
                    Vector3 throwTo = sim.Paths.ClampDash(throwFrom, throwFrom + dir * sim.ThrowReach(unit));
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
                    var attacker = sim.GetUnit(pending[0].AttackerId);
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
            p.y = selected.IsRanged ? BattleSimulation.LineHeightAt(from, hoverPoint, along) : from.y;   // melee sweeps stay level
            return p;
        }

        /// <summary>Point-targeted preview: the line or circle the action would cover, with the enemies it would catch ringed.</summary>
        /// <summary>Who an ability takes along (Stride In Unison: ActionBehavior.GatherRadius): the ring around the user, and
        /// the allies inside it ringed. Nothing for one that takes no one.</summary>
        private void DrawGatherRing(Unit unit, Vector3 from)
        {
            // Who it takes along (Stride In Unison): the ring around the user, and the allies inside it ringed.
            float gather = ActionBehaviors.Get(selected.BehaviorId).GatherRadius(unit, selected);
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
        private float placeYaw = float.NaN;           // NaN: not turned yet (across the line from the unit to the cursor)

        /// <summary>Which way the placed shape runs, in degrees: as turned with R, else across the line from 'from' to 'at'.</summary>
        private float PlaceYaw(Vector3 from, Vector3 at) { return float.IsNaN(placeYaw) ? WallBehavior.DefaultFacing(from, at) : placeYaw; }

        /// <summary>While a rotatable ability is being aimed, holding R turns it (unscaled time: it turns while the battle is paused).</summary>
        private void UpdatePlaceTurn(Unit unit)
        {
            if (mode != Mode.PickTarget || selected == null || !ActionBehaviors.Get(selected.BehaviorId).Rotatable(selected) || !Input.GetKey(KeyCode.R)) return;
            placeYaw = Mathf.Repeat(PlaceYaw(PlannedPosition(unit), hoverPoint) + PlaceTurnSpeed * Time.unscaledDeltaTime, 360f);
        }

        /// <summary>Obstruction's wall where it would stand: its length across the point, turned as R left it.</summary>
        private void DrawWallPreview(Unit unit, Vector3 from)
        {
            bool inRange = Vector3.Distance(from, hoverPoint) <= sim.ReachNow(unit, selected);
            Color c = inRange ? SelectionColor : InvalidTargetColor;
            var b = ActionBehaviors.Get(selected.BehaviorId);
            float half = b.Param(selected, "length") / 2f, thick = Mathf.Max(0.2f, b.Param(selected, "thickness") / 2f);
            Vector3 dir = WallBehavior.Direction(from, hoverPoint, PlaceYaw(from, hoverPoint));
            Vector3 side = new Vector3(-dir.z, 0f, dir.x) * thick;
            Vector3 a = hoverPoint - dir * half, e = hoverPoint + dir * half;
            markers.Polyline(new[] { a + side, e + side, e - side, a - side, a + side }, c, 0.06f);
            markers.Circle(a, 0.35f, c, 0.05f, 16);
            markers.Circle(e, 0.35f, c, 0.05f, 16);
        }

        private void DrawAreaPreview(Unit unit, Vector3 from)
        {
            if (ActionBehaviors.Get(selected.BehaviorId).Rotatable(selected)) { DrawWallPreview(unit, from); return; }
            if (selected.Shape == AreaShape.Cone)
            {
                // A cone from the unit toward the cursor (Repress): its reach is its radius, wherever the cursor is.
                var edge = WorldMarkers.ConeOutline(from, hoverPoint - from, unit.ActionStat(selected, ActionStat.AreaRadius), selected.ConeAngle);
                var loop = new Vector3[edge.Length + 1]; System.Array.Copy(edge, loop, edge.Length); loop[edge.Length] = edge[0];
                markers.Polyline(loop, SelectionColor, 0.06f);
            }
            else if (selected.Shape == AreaShape.Line)
            {
                Vector3 dir = hoverPoint - from; dir.y = 0f;
                if (dir.sqrMagnitude < 1e-4f) return;
                dir.Normalize();
                Vector3 side = Vector3.Cross(Vector3.up, dir) * (selected.LineWidth / 2f);
                // A straight line from the caster through the aimed point (see BattleSimulation.LineHeightAt).
                float aimDist = Mathf.Min(Vector3.Distance(Flat(from), Flat(hoverPoint)), sim.ReachNow(unit, selected));
                Vector3 bend = LinePoint(from, dir, aimDist), end = LinePoint(from, dir, sim.ReachNow(unit, selected));
                markers.Polyline(new[] { from + side, bend + side, end + side, end - side, bend - side, from - side, from + side }, SelectionColor, 0.05f);
                markers.Circle(hoverPoint, 0.3f, SelectionColor, 0.05f, 24);
            }
            else
            {
                bool inRange = Vector3.Distance(from, hoverPoint) <= sim.ReachNow(unit, selected);
                float radius = selected.AreaRadius > 0f ? unit.ActionStat(selected, ActionStat.AreaRadius) : 0.5f;
                markers.Circle(hoverPoint, radius, inRange ? SelectionColor : InvalidTargetColor, 0.06f, 64);
                if (!inRange || selected.Shape != AreaShape.Circle) return;
            }
            var planned = PlannedUnit(unit);
            foreach (var hit in sim.UnitsInArea(planned, selected, hoverPoint))
            {
                markers.Circle(hit.Position, hit.BodyRadius + 0.3f, ValidTargetColor, 0.08f);
                float? combo = ComboMargin(planned, selected, hit);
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
            if (mode == Mode.PickTarget && selected != null) DrawComboLabels(unit);
            if (mode == Mode.PickMove) DrawMoveLabel();

            if (e.type == UnityEngine.EventType.KeyDown && e.keyCode == KeyCode.Escape) { Back(); e.Use(); return; }
            if (e.type == UnityEngine.EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) &&
                mode == Mode.ChooseAction && plan.Count > 0) { e.Use(); ConfirmPlan(); return; }
            if (e.type == UnityEngine.EventType.KeyDown && e.keyCode != KeyCode.None && HandleHotkey(unit, e.keyCode)) { e.Use(); return; }

            var stoppable = new List<Unit>();
            if (mode == Mode.ChooseAction)
            {
                foreach (var other in sim.State.Units)
                    if (other.Team == Team.Player && sim.CanStopOrder(other.Id)) stoppable.Add(other);
            }

            float width = PanelWidth;
            float height = 56f;
            LayoutTiles(unit);
            if (mode == Mode.PickDash) height += 4f;   // header and hint only: the dash is picked in the world
            else if (mode == Mode.ChooseAction) height += ButtonRows(unit) * (ButtonHeight + ButtonGap);
            else height += 34f;
            if (plan.Count > 0) height += 52f;
            if (stoppable.Count > 0) height += 28f;
            panelRect = new Rect((UiScale.Width - width) / 2f, UiScale.Height - height - 4f, width, height);
            BottomReserved = height + 4f;
            GUI.Box(panelRect, GUIContent.none);

            var title = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
            float x = panelRect.x + 10f, y = panelRect.y + 6f;
            GUI.Label(new Rect(x, y, width - 20f, 20f), Header(unit), title);
            y += 20f;
            var hint = new GUIStyle(GUI.skin.label);
            if (!string.IsNullOrEmpty(message)) hint.normal.textColor = new Color(1f, 0.75f, 0.4f);
            GUI.Label(new Rect(x, y, width - 20f, 20f), !string.IsNullOrEmpty(message) ? message : Hint(), hint);
            y += 24f;

            ClearTip();
            tipUnit = unit;   // the popup shows this unit's numbers (upgrades and statuses included)
            bool changed;
            switch (mode)
            {
                case Mode.ChooseAction: changed = DrawChooseAction(unit, x, ref y, stoppable); break;
                case Mode.PickDash: changed = false; break;
                case Mode.Mesmer: changed = DrawMesmer(unit, x, ref y); break;
                case Mode.Grapple: changed = DrawGrapple(unit, x, ref y); break;
                default: changed = DrawPicking(unit, x, ref y); break;
            }
            if (changed || !Active) return;

            // While picking a target, keep the chosen ability's description up so its rules are in view.
            if ((mode == Mode.PickTarget || mode == Mode.PickDestination) && selected != null)
            {
                tipTitle = selected.DisplayName; tipBody = selected.Description; tipStats = null; tipSections = ActionStats(selected, tipUnit); tipWarning = null;
                tipAnchor = new Rect(panelRect.x, panelRect.y, 0f, 0f);
            }
            DrawTip();   // last, so it draws over the panel

            if (mode == Mode.PickTarget) DrawHoverPreview(unit, e.mousePosition);
            if (mode == Mode.PickMove) DrawSightLabel(e.mousePosition);

            if (e.type == UnityEngine.EventType.MouseDown && !panelRect.Contains(e.mousePosition) && !UnitPanel.ScreenRect.Contains(e.mousePosition))
            {
                // A single-target ability: the click waits for the release (a click), or held FreeAimSeconds it is aimed freely.
                if (e.button == 0 && FreeAimable()) { aimHoldStart = Time.unscaledTime; aimHoldScreen = GuiToScreen(e.mousePosition); }
                else if (e.button == 0 && mode != Mode.ChooseAction) HandleWorldClick(unit, GuiToScreen(e.mousePosition));
                if (e.button == 0) e.Use();   // middle and right mouse belong to the camera (pan, rotate)
            }
            // Right-click backs out, but only a click: a right-drag rotates the camera.
            if (e.type == UnityEngine.EventType.MouseUp && e.button == 1 && suppressBack) { suppressBack = false; e.Use(); }   // the end of a prediction's hold
            else if (e.type == UnityEngine.EventType.MouseUp && e.button == 1 && !panelRect.Contains(e.mousePosition) &&
                (Rig == null || !Rig.RightDragged)) { Back(); e.Use(); }
        }

        private string Header(Unit unit)
        {
            switch (mode)
            {
                case Mode.PickTarget:
                    if (redirecting)
                        return GameText.Format("orders.popup.redirect", "{0}: {1}, redirect the bullet ({2} left)", unit.DisplayName, selected.DisplayName, sim.RedirectsLeft(unit));
                    if (releasing)
                        return GameText.Format("orders.popup.charging", "{0}: charging {1}  {2:0.00}s ({3:0}%)", unit.DisplayName, selected.DisplayName,
                            unit.ActiveAction != null ? sim.Now - unit.ActiveAction.StartedAt : 0f, sim.ChargeLevel(unit) * 100f);
                {
                    string name = selectedTranscend ? GameText.Format("orders.header.transcended", "TRANSCENDED {0}", selected.DisplayName) : selected.DisplayName;
                    float range = selected.BehaviorId == "dash" ? sim.DashReach(PlannedUnit(unit), selectedTranscend) : sim.ReachNow(unit, selected);
                    return selected.Targeting == TargetType.Position
                        ? GameText.Format("orders.header.pick_point", "{0}: click a point for {1} (range {2:0.#}m)", unit.DisplayName, name, range)
                        : GameText.Format("orders.header.pick_target", "{0}: click a target for {1} (range {2:0.#}m)", unit.DisplayName, name, range);
                }
                case Mode.PickMove:
                    if (releasing) return GameText.Format("orders.header.move_charging", "{0}: click the ground to walk there charging ({1:0}% speed)", unit.DisplayName, sim.ChargeMoveSpeedMultiplier * 100f);
                    return unit.Grapple != null ? GameText.Format("orders.header.move_carrying", "{0}: click the ground to move there, carrying {1}", unit.DisplayName, HeldName(unit))
                                                : GameText.Format("orders.header.move", "{0}: click the ground to move there (lit units: in sight from there)", unit.DisplayName);
                case Mode.PickDestination:
                    if (pickingSecond) return GameText.Format("orders.header.pick_second", "{0}: click the unit to swap {1} with ({2})", unit.DisplayName, destinationFor != null ? destinationFor.DisplayName : "it", selected.DisplayName);
                    bool self = destinationFor != null && destinationFor.Id == unit.Id;
                    string named = selectedTranscend ? GameText.Format("orders.header.transcended", "TRANSCENDED {0}", selected.DisplayName) : selected.DisplayName;
                    return self ? GameText.Format("orders.header.pick_destination_self", "{0}: click where you go for {1}", unit.DisplayName, named)
                                : GameText.Format("orders.header.pick_destination", "{0}: click where {1} goes for {2}", unit.DisplayName, destinationFor != null ? destinationFor.DisplayName : "it", named);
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
                    var attacker = sim.GetUnit(pending[0].AttackerId);
                    return GameText.Format("orders.popup.dodged", "{0} dodged {1}! Pick where to dash", unit.DisplayName, attacker != null ? attacker.DisplayName : GameText.Get("orders.popup.dodged_unknown", "an attack"));
                }
                default:
                    return GameText.Format("orders.header.orders", "Orders for {0}    HP {1:0}/{2:0}   Strain {3:0}/{4:0}{5}",
                        unit.DisplayName, unit.Health, unit.MaxHealth, unit.Strain, unit.MaxStrain,
                        unit.MaxEnergy > 0f ? GameText.Format("orders.header.energy", "   Energy {0:0}/{1:0}", unit.Energy, unit.MaxEnergy) : "");
            }
        }

        private string Hint()
        {
            switch (mode)
            {
                case Mode.PickDash: return GameText.Get("orders.hint.dodge_dash", "Click a point inside the ring to dash there: out of the attack's reach, or it lands anyway.");
                case Mode.ChooseAction:
                {
                    if (plan.Count > 0) return GameText.Get("orders.hint.waypoints", "Shift-click more waypoints, click without Shift to finish, or Confirm / Enter to send it.");
                    var followup = Current != null ? Followup(Current) : null;
                    if (followup != null) return FollowupOpen(Current, followup) ? GameText.Format("orders.hint.followup_open", "Press {0}: {1} again, no aiming. Hold Space to focus.", FollowupKeyName(Current, followup), followup.DisplayName)
                                                                  : GameText.Format("orders.hint.followup", "Press {0} again: {1} on the same target. Hold Space to focus.", FollowupKeyName(Current, followup), followup.DisplayName);
                    return GameText.Get("orders.hint.choose", "Keys 1-0, - = [ ] abilities, G dash; hold one to Transcend it. Shift-click moves for waypoints. Hold Space to focus (sheds strain).");
                }
                case Mode.Mesmer: return GameText.Get("orders.hint.mesmer", "Keep striking, or stop and give a normal order. Any other order ends the counter.");
                case Mode.Grapple: return GameText.Get("orders.hint.grapple", "1 keep headbutting, click or 2 throw now (toward the cursor), F move while carrying them.");
                case Mode.PickDestination: return pickingSecond ? GameText.Get("orders.hint.pick_second", "Click the second unit. Right-click or Esc to pick another first unit.") : GameText.Get("orders.hint.pick_destination", "Click a point inside the ring. Right-click or Esc to pick another unit.");
                default:
                    return redirecting ? GameText.Get("orders.hint.redirect", "Click an enemy the bullet can see (green) to send it on. Esc or Stop ends it.")
                         : releasing ? GameText.Get("orders.hint.charging", "Hold Space to keep charging (time runs slowly). Click to release it there. F walks on charging (slowed).")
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
        private static int TopTileCount(Unit unit) { return Slots(unit).Count(a => InTopRow(unit, a)) + (DashOf(unit) != null ? 1 : 0) + (unit.IsMakina ? 0 : 1) + 1; }

        /// <summary>The class abilities' tiles (the rows under the top one).</summary>
        private static int ClassTileCount(Unit unit) { return Slots(unit).Count(a => !InTopRow(unit, a)); }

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
            string detail = ActionDetail(unit, def, out usable, out why);
            string name = ActionBehaviors.Get(def.BehaviorId).NameFor(unit, def);   // a staged follow-up goes by its stage's name (Scepter Of Tyranny)
            SetActionTip(rect, def, usable ? null : GameText.Format("orders.button.cant_use", "Can't use now: {0}", why));
            if (NoAiming(def) && UiScale.Hovering(rect)) { hoverReachDef = def; hoverReachFrame = Time.frameCount; }
            var e = Event.current;
            if (usable && CanTranscendNow(def) && e.type == UnityEngine.EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                BeginHold(def, KeyCode.None);
                e.Use();
            }
            GUI.enabled = usable;
            bool chainStage = IsChainStage(unit, def);   // an open follow-up in its opener's slot
            bool openFollowup = usable && FollowupOpen(unit, def);   // open by itself (Baneful Domain), even with another follow-up up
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
            if (CanTranscendNow(def))
            {
                Fill(new Rect(rect.x + 1f, rect.y + 3f, 3f, rect.height - 6f), new Color(TranscendColor.r, TranscendColor.g, TranscendColor.b, usable ? 0.9f : 0.35f));
                if (def == holdDef && !holdFired) Fill(new Rect(rect.x + 2f, rect.yMax - 5f, (rect.width - 4f) * HoldProgress, 3f), TranscendColor);
                return false;   // pressed through the hold
            }
            if (clicked) { PressAbility(unit, def); return true; }   // like its key: an open follow-up repeats on the same target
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
            if (Event.current.type != UnityEngine.EventType.Repaint || plan.Count > 0) return;   // a later order's cooldowns aren't known yet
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

            var def = Transcending ? selected : holdDef;
            if (def == null) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            string text = Transcending
                ? GameText.Format("orders.popup.transcended", "TRANSCENDED {0}   (+{1:0} strain)", def.DisplayName.ToUpperInvariant(), TranscendStrainNow(def))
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

        /// <summary>A tile's small line: energy and strain costs, or the time left on cooldown.</summary>
        private string ActionDetail(Unit unit, ActionDefinition def, out bool usable, out string why)
        {
            usable = true; why = null;
            var parts = new List<string>();
            float cost = sim.EnergyCostOf(unit, def);
            if (cost > 0f) parts.Add(GameText.Format("orders.button.energy", "{0:0} energy", cost));
            float strain = sim.StrainCostOf(unit, def, unit.LastActionTargetId);   // follow-up discounts are against the last target
            if (Mathf.Abs(strain) > 0.5f) parts.Add(GameText.Format("orders.button.strain", "{0:+0;-0} {1}", strain, StrainWord(unit)));
            string detail = string.Join(" · ", parts.ToArray());
            if (plan.Count > 0) return detail;   // a later order's resources are only known when it starts
            usable = sim.CanAfford(unit, def, out why);
            float readyAt;
            if (!usable && why == "cooldown" && unit.CooldownReadyAt.TryGetValue(def.Id, out readyAt))
                detail = GameText.Format("orders.button.cooldown", "cooldown {0:0.00}s", readyAt - sim.Now);
            return detail;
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

        /// <summary>What 'u''s strain is called in a cost, lower case: "strain", or its own name for it (the Forsaken: "entropy").</summary>
        private static string StrainWord(Unit u)
        {
            return u != null && !string.IsNullOrEmpty(u.StrainName) ? u.StrainName.ToLowerInvariant() : GameText.Get("orders.word.strain", "strain");
        }

        /// <summary>The notice for an order that can't be given: "Can't from there: ..." with a plan queued, else "Can't: ...".</summary>
        private string CantMessage(string reason)
        {
            return plan.Count > 0 ? GameText.Format("orders.notice.cant_from_there", "Can't from there: {0}", reason) : GameText.Format("orders.notice.cant", "Can't: {0}", reason);
        }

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
            var followup = Followup(unit);
            var slots = Slots(unit);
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
            bool rooted = plan.Count == 0 && unit.IsRooted;
            if (!unit.IsMakina)   // a Makina can't move
            {
                var moveRect = TopRect(index++, x, y);
                SetTip(moveRect, GameText.Get("orders.button.move", "Move"), GameText.Get("orders.button.move_tip", "Walk to any point on the navmesh. Hold Shift to click waypoints to walk through on the way."),
                    GameText.Format("orders.button.move_speed", "speed {0:0.#} m/s", unit.EffectiveMoveSpeed()), rooted ? GameText.Get("orders.notice.immobilized", "Can't move: immobilized") : null);
                GUI.enabled = !rooted;
                if (Tile(moveRect, "F", GameText.Get("orders.button.move", "Move"), rooted ? GameText.Get("orders.button.rooted", "rooted") : GameText.Format("orders.button.move_tile", "{0:0.#} m/s", unit.EffectiveMoveSpeed()), MoveIcon))
                {
                    GUI.enabled = true; mode = Mode.PickMove; message = null; return true;
                }
                GUI.enabled = true;
            }
            var dash = DashOf(unit);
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

            if (plan.Count > 0)
            {
                string steps = string.Join("   ", plan.Select((p, i) => (i + 1) + ". " + p.Label).ToArray());
                GUI.Label(new Rect(x, y, panelRect.width - 20f, 20f), GameText.Format("orders.plan.row", "Plan: {0}", steps));
                y += 20f;
                if (GUI.Button(new Rect(x, y, bw, 24f), GameText.Get("orders.plan.confirm", "Confirm (Enter)"))) { ConfirmPlan(); return true; }
                if (GUI.Button(new Rect(x + bw + gap, y, bw, 24f), GameText.Get("orders.plan.undo", "Undo (Bksp)"))) { plan.RemoveAt(plan.Count - 1); return true; }
                if (GUI.Button(new Rect(x + 2f * (bw + gap), y, bw, 24f), GameText.Get("orders.plan.clear", "Clear"))) { plan.Clear(); return true; }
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
                    message = GameText.Format("orders.notice.stopped_other", "{0} stopped; it will ask for orders next.", other.DisplayName);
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
            if (strike) { MesmerStrike(unit); return true; }
            if (stop) { MesmerStop(unit); return true; }
            return false;
        }

        private void MesmerStrike(Unit unit)
        {
            sim.SubmitCommand(UnitCommand.UseAction(unit.Id, unit.MesmerStrike, unit.MesmerTargetId));
            Next();
        }

        private void MesmerStop(Unit unit)
        {
            sim.CancelMesmer(unit.Id);
            mode = Mode.ChooseAction;
            message = GameText.Get("orders.notice.counter_stopped", "Counter stopped. Orders?");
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
            bool headbutts = sim.HoldHeadbutts(unit);   // Subjugate headbutts; Grasp and Impel just holds
            SetTip(holdRect, headbutts ? GameText.Get("orders.popup.grapple_headbutt", "Keep headbutting") : GameText.Get("orders.popup.grapple_hold", "Keep holding"),
                headbutts ? GameText.Get("orders.popup.grapple_headbutt_tip", "Stand and keep hold: headbutt again, then choose again.") : GameText.Get("orders.popup.grapple_hold_tip", "Stand and keep hold a moment, then choose again."));
            bool awaiting = sim.AwaitingThrow(unit);
            SetTip(throwRect, GameText.Get("orders.popup.grapple_throw", "Throw now"), GameText.Get("orders.popup.grapple_throw_tip", "Wind up the throw and hurl them toward the cursor (or click the ground to throw that way)."));
            SetTip(moveRect, GameText.Get("orders.button.move", "Move"), headbutts ? GameText.Get("orders.popup.grapple_move_headbutt_tip", "Walk somewhere, carrying them. You keep headbutting on the way.") : GameText.Get("orders.popup.grapple_move_tip", "Walk somewhere, carrying them."));
            var old = GUI.backgroundColor;
            GUI.backgroundColor = FollowupColor;
            GUI.enabled = !awaiting;   // the grab is up: throwing is all that's left
            bool hold = GUI.Button(holdRect, "1  " + (headbutts ? GameText.Get("orders.popup.grapple_headbutt", "Keep headbutting") : GameText.Get("orders.popup.grapple_hold", "Keep holding")));
            GUI.backgroundColor = old;
            GUI.enabled = true;
            var throwDef = sim.ThrowActionOf(unit);   // a throw of its own (Impel) goes by its name
            bool toss = GUI.Button(throwRect, "2  " + (throwDef != null && unit.Grapple != null && throwDef != unit.Grapple.Definition ? throwDef.DisplayName : GameText.Get("orders.popup.grapple_throw_button", "Throw")));
            GUI.enabled = !awaiting;
            bool move = GUI.Button(moveRect, GameText.Get("orders.popup.grapple_move", "F  Move (carrying)"));
            GUI.enabled = true;
            y += 34f;
            if (hold) { GrappleHold(unit); return true; }
            if (toss) { GrappleThrow(unit); return true; }
            if (move) { mode = Mode.PickMove; message = null; return true; }
            return false;
        }

        private bool DrawPicking(Unit unit, float x, ref float y)
        {
            if (redirecting) { if (GUI.Button(new Rect(x, y, 120f, 28f), GameText.Get("orders.popup.redirect_stop", "Stop (Esc)"))) { StopRedirect(); return true; } }
            else if (releasing) GUI.Label(new Rect(x, y, panelRect.width - 20f, 28f), GameText.Get("orders.popup.charge_note", "Can't be cancelled. Any damage breaks the charge. F: walk on charging."));
            else if (GUI.Button(new Rect(x, y, 100f, 28f), GameText.Get("orders.button.back", "Back"))) { Back(); return true; }
            y += 34f;
            if (plan.Count > 0)
                GUI.Label(new Rect(x, y, panelRect.width - 20f, 20f),
                    GameText.Format("orders.plan.row", "Plan: {0}", string.Join("   ", plan.Select((p, i) => (i + 1) + ". " + p.Label).ToArray())));
            return false;
        }


        private void DrawHoverPreview(Unit unit, Vector2 mouse)
        {
            if (selected == null || selected.Targeting == TargetType.Position || hovered == null) return;
            string preview = TargetPreview(PlannedUnit(unit), selected, hovered);
            int lines = preview.Split('\n').Length;
            GUI.Box(new Rect(mouse.x + 18f, mouse.y + 4f, 330f, 8f + lines * 17f), preview);
        }

        /// <summary>"COMBO" over every target this ability would still catch stunned (dodge 0) when it lands.</summary>
        private void DrawComboLabels(Unit unit)
        {
            var cam = Cam;
            if (cam == null || Context == null || Context.Registry == null || !IsOffensive(selected)) return;
            var planned = PlannedUnit(unit);
            IEnumerable<Unit> candidates = selected.Targeting == TargetType.Position
                ? (hoverOnGround ? sim.UnitsInArea(planned, selected, hoverPoint) : Enumerable.Empty<Unit>())
                : sim.State.Units.Where(o => o.IsAlive && Pickable(unit, o));
            var style = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            foreach (var other in candidates)
            {
                string reason;
                if (selected.Targeting != TargetType.Position && !CanTarget(planned, selected, other, out reason)) continue;
                float? combo = ComboMargin(planned, selected, other);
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
