using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using UIDocument = UnityEngine.UIElements.UIDocument;
using VisualElement = UnityEngine.UIElements.VisualElement;
using Label = UnityEngine.UIElements.Label;
using Button = UnityEngine.UIElements.Button;
using PickingMode = UnityEngine.UIElements.PickingMode;
using static UnityEngine.UIElements.UQueryExtensions;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Plays a TutorialDefinition over a battle. CampaignScreens starts it (Begin) just before launching the battle; from
    /// then on it shows one step at a time as a popup and watches for the step's goal:
    ///   orders given        BattleSimulation.CommandSubmitted / MoveCancelled (moves, waypoints, Focus, plans, stopping a walk);
    ///   what happens        the timeline as it plays (PlaybackDirector.OnEventDispatched): abilities starting, hits, dodges and
    ///                       dash, out-of-range orders, enemies falling, a scripted attack landing or not, so a goal completes
    ///                       when the player sees it happen;
    ///   the camera and keys TacticsCamera's by-hand counters and Input.
    /// The popup and checklist are UI Toolkit (Assets/UI/Tutorial/Tutorial.uxml, inside the orders document).
    /// A step is guided unless it says FreeOrders: squad members other than its UnitClass wait their turns out, and once
    /// the player has given the order the step asks for, the squad waits (OrderInputState.AutoOrder) until the step is
    /// judged, so there is never a turn to fill that the step didn't ask for.
    /// A Continue step holds the battle: playback freezes and the order panel greys out (PlayerOrdersUI.Suspended) until it
    /// is dismissed. A goal step leaves the battle running. As each step starts it may place units (BattleSimulation.
    /// SpawnUnitNow: enemies, or a new squad member) and cover (WallSystem.PlaceCover), restore either side, give enemies
    /// scripted orders (BattleSimulation.SubmitCommand: held enemies carry them out), and set whether the enemies fight
    /// (TutorialEnemies: held enemies get IdleAI) and whether the squad dodges every attack. It decides which order tiles
    /// the squad has (PlayerOrdersUI.TileFilter: only those a step has added, pulsing as they arrive), can wait out the
    /// squad's turns until a scripted attack is coming (OrderInputState.AutoOrder), and can point the camera at a unit's
    /// strain bar (BattleHUD.HighlightedStrain). A step whose scripted attack gets through (AvoidAttack, BlockAttack) runs
    /// again. From a step on, a checklist of optional things to try can show on the left.
    /// The battle is scripted (BattleSimulation.HoldVictory): it doesn't end when the enemies are down; once the last step is
    /// done it ends as a win, a closing popup comes up (the replay can be watched behind it) and its button leaves; Exit
    /// leaves at any time. Either way OnExit fires.
    /// </summary>
    [DefaultExecutionOrder(-50)]   // takes Enter (Submit) before the orders read their keys
    public class TutorialRunner : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Controller = s.Controller;
            Director = s.Director;
            Orders = s.Orders;
            CameraRig = s.CameraRig;
            Hud = s.Hud;
        }

        public BattleController Controller;
        public PlaybackDirector Director;
        public PlayerOrdersUI Orders;
        [Tooltip("The tactical camera rig; found automatically if left empty.")]
        public TacticsCamera CameraRig;
        public BattleHUD Hud;
        [Tooltip("The document the popup is in (Assets/UI/Orders/Orders.uxml holds Assets/UI/Tutorial/Tutorial.uxml); the orders UI's if left empty.")]
        public UIDocument Document;
        [Tooltip("Width of the step popup, in GUI units.")]
        public float PopupWidth = 430f;
        [Tooltip("Width of each checklist entry, in GUI units.")]
        public float ChecklistWidth = 300f;
        [Tooltip("Playback seconds after a watched attack resolves before it counts as having missed (its hits come with it).")]
        public float SettleSeconds = 0.3f;
        [Tooltip("Battle seconds a step waits out the squad's turns for its scripted attack to start, before giving up and handing the turn over.")]
        public float AutoWaitGiveUp = 6f;

        /// <summary>The player left the tutorial (finished it, or Exit). The battle is over by then.</summary>
        public event System.Action OnExit;

        public bool Running { get { return tutorial != null; } }
        public TutorialStep Current { get { return tutorial != null && index >= 0 && index < tutorial.Steps.Count ? tutorial.Steps[index] : null; } }

        private TutorialDefinition tutorial;
        private BattleSimulation sim;
        private int index = -1;
        private bool done;              // every step finished: the closing popup is up
        private int progress;           // how many times the current goal has happened
        private bool collapsed;         // a goal step's popup shrunk to one line ("Got it")
        private bool locked;            // the player gave the step's order: the squad waits until the step is judged
        private float lockedAt;         // battle time it locked
        private float stepStartClock;   // playback time the step started at (Wait)
        private float stepStartSim;     // battle time it started at (AutoWait's give-up)
        private float panAt, rotateAt, zoomAt;   // the camera counters when the step started
        private int frameOfOrders = -1;          // QueueOrders: orders given in one frame, per unit
        private readonly Dictionary<string, int> ordersThisFrame = new Dictionary<string, int>();
        private readonly HashSet<string> justDodged = new HashSet<string>();     // DodgeDash: player units that dodged and may dash
        private readonly HashSet<string> enemiesShown = new HashSet<string>();   // enemies alive as playback shows them
        private readonly HashSet<string> removed = new HashSet<string>();        // enemies a step took off the field (RemoveEnemies)
        private readonly Dictionary<string, UnitDefinition> classOf = new Dictionary<string, UnitDefinition>();   // squad unit id -> its class

        // Order tiles (PlayerOrdersUI.TileFilter): what steps have added and what pulses.
        private readonly HashSet<string> revealed = new HashSet<string>();
        private readonly HashSet<string> revealedBefore = new HashSet<string>();   // as the current step started
        private readonly HashSet<string> pulsing = new HashSet<string>();          // added by this step and not hovered yet
        private readonly HashSet<string> highlighted = new HashSet<string>();      // Highlight tiles not hovered yet
        private bool pulseAllNew;                                                  // this step added every tile (*)

        // The watched attack (AvoidAttack / BlockAttack), as playback shows it.
        private string attackerId;        // the enemy winding it up (null: not started yet)
        private float resolvedClock = -1f;   // playback time it resolved or was interrupted at
        private bool projectileOut;       // it fired a projectile still in flight
        private float projectileSince;
        private bool hitLanded, blockedHit;   // it hit a squad member (through no guard / into a guard)
        private bool transcendedThisTry;  // a squad member started a Transcended ability since the try began
        private bool retried;             // the step failed at least once: the popup says so
        private bool handedOver;          // AutoWait: the squad got its turn this try
        private readonly HashSet<UnitCommand> autoCommands = new HashSet<UnitCommand>();   // orders AutoOrder gave (not the player's: no lock, no goal)

        // The checklist (TutorialDefinition.Checklist).
        private bool checklistShown;
        private bool[] checks = new bool[0];

        // ------------------------------------------------------------------ starting and ending

        /// <summary>
        /// Run 'definition' over the battle about to be launched: call just before BattleLauncher.Launch. Its rules go on the
        /// simulation as soon as that is made (BattleController.OnSimCreated), before it runs.
        /// </summary>
        public void Begin(TutorialDefinition definition)
        {
            if (definition == null) return;
            tutorial = definition;
            index = -1; done = false;
            revealed.Clear(); revealedBefore.Clear(); pulsing.Clear(); highlighted.Clear();
            checklistShown = false;
            checks = new bool[definition.Checklist.Count];
            if (Director == null && Controller != null) Director = Controller.Director;
            Controller.OnSimCreated -= Attach;
            Controller.OnSimCreated += Attach;
        }

        private void Attach(BattleSimulation s)
        {
            Controller.OnSimCreated -= Attach;
            sim = s;
            sim.HoldVictory = true;
            sim.PlayerHealthFloor = tutorial.SquadHealthFloor;
            sim.HoldEnemies = true;   // until a step lets them fight (StartStep)
            sim.CommandSubmitted += OnCommand;
            sim.MoveCancelled += OnMoveCancelled;
            Director.OnEventDispatched -= OnEvent;
            Director.OnEventDispatched += OnEvent;
            if (Orders != null)
            {
                Orders.TileFilter = TileFor;
                Orders.TilePulse = PulseFor;
                Orders.State.AutoOrder = AutoOrderFor;
            }
            classOf.Clear();
            foreach (var p in Controller.Context.Placements)
                if (p.Team == Team.Player && p.View != null && p.Definition != null) classOf[p.View.UnitId] = p.Definition;
            // Attacks only a script uses are in no unit's kit: the views learn their names and looks from the opening
            // state's ExtraActions (records keep it), as they do Broken Ascension's.
            foreach (var step in tutorial.Steps)
                foreach (var order in step.EnemyOrders)
                {
                    var def = order != null ? order.Ability : null;
                    if (def == null || sim.Timeline.InitialState.ExtraActions.Contains(def)) continue;
                    sim.Timeline.InitialState.ExtraActions.Add(def);
                    sim.State.ExtraActions.Add(def);
                }
            enemiesShown.Clear();
            foreach (var spawn in tutorial.StartingEnemies) Place(spawn);
            StartStep(0);
        }

        /// <summary>Leave: end the battle (a win once every step is done) and tell CampaignScreens.</summary>
        public void Exit()
        {
            if (sim != null)
            {
                sim.CommandSubmitted -= OnCommand;
                sim.MoveCancelled -= OnMoveCancelled;
                sim.FinishBattle(done ? BattleOutcome.PlayerVictory : BattleOutcome.PlayerDefeat);
            }
            Unhook();
            tutorial = null;
            sim = null;
            if (OnExit != null) OnExit();
        }

        private void Unhook()
        {
            if (Director != null) { Director.OnEventDispatched -= OnEvent; Director.Paused = false; }
            if (Orders != null)
            {
                Orders.Suspended = false;
                Orders.TileFilter = null;
                Orders.TilePulse = null;
                if (Orders.State.AutoOrder == (System.Func<Unit, string, UnitCommand>)AutoOrderFor) Orders.State.AutoOrder = null;
            }
            if (Hud != null) Hud.HighlightedStrain = null;
        }

        private void OnDestroy()
        {
            if (Controller != null) Controller.OnSimCreated -= Attach;
            if (sim != null) { sim.CommandSubmitted -= OnCommand; sim.MoveCancelled -= OnMoveCancelled; }
            if (Running) Unhook();
        }

        // ------------------------------------------------------------------ steps

        private void StartStep(int i)
        {
            index = i;
            progress = 0;
            justDodged.Clear();
            collapsed = false;
            retried = false;
            pulsing.Clear(); highlighted.Clear(); pulseAllNew = false;
            autoCommands.Clear();   // any AutoOrderFor gave and nobody sent
            revealedBefore.Clear(); revealedBefore.UnionWith(revealed);
            if (Hud != null) Hud.HighlightedStrain = null;
            var step = Current;
            if (step == null) { Finish(); return; }
            stepStartClock = Director.PlaybackClock;
            stepStartSim = sim.Now;
            if (CameraRig != null) { panAt = CameraRig.PannedByInput; rotateAt = CameraRig.RotatedByInput; zoomAt = CameraRig.ZoomedByInput; }
            if (step.RemoveEnemies)
            {
                foreach (var u in sim.State.Units) if (u.Team == Team.Enemy && u.IsAlive) removed.Add(u.Id);   // their deaths don't count as kills
                sim.DevKillTeam(Team.Enemy);   // HoldVictory: the battle goes on
            }
            if (step.RestoreSquad) sim.DevRestoreTeam(Team.Player);
            if (step.RestoreEnemies) sim.DevRestoreTeam(Team.Enemy);
            foreach (var spawn in step.Spawns) Place(spawn);
            if (step.SquadUnkillable) sim.DevGrantTeamStatus(Team.Player, StatusIds.Unkillable, StatusFlags.Unkillable);
            if (step.EndEnemyRecovery)
                foreach (var u in sim.State.Units.ToList())
                    if (u.Team == Team.Enemy && u.IsAlive && u.Phase == UnitPhase.Recovery) sim.DevEndRecovery(u.Id);
            foreach (var cover in step.Cover) PlaceCover(cover);
            foreach (var id in step.Reveal)
            {
                if (string.IsNullOrEmpty(id)) continue;
                string tile = id.Trim();
                if (tile == "*") pulseAllNew = !revealed.Contains("*");
                else if (!revealed.Contains(tile) && !revealed.Contains("*")) pulsing.Add(tile);
                revealed.Add(tile);
            }
            foreach (var id in step.Highlight) if (!string.IsNullOrEmpty(id)) highlighted.Add(id.Trim());
            if (step.ShowChecklist) checklistShown = true;
            sim.PlayersAlwaysDodge = step.SquadAlwaysDodges;
            sim.NoDodges = step.NoDodges && !step.SquadAlwaysDodges;
            sim.HoldEnemies = step.Enemies != TutorialEnemies.Fight;   // battle settings: recorded, so forks and saved battles match
            BeginTry(step);
            var look = step.CameraOn != null ? FirstOfClass(step.CameraOn) : null;
            if (look != null)
            {
                if (CameraRig != null) CameraRig.FocusOn(look.Position);
                if (step.HighlightStrain && Hud != null) Hud.HighlightedStrain = look.Id;
            }
            Hold(step.Goal == TutorialGoal.Continue);
            Director.PlayUntil(sim.Now);   // so what was just placed or healed shows now, while the battle waits for orders
            if (Orders != null) Orders.State.Reconsider();   // the unit up for orders now may be one AutoWait takes
        }

        private void NextStep() { StartStep(index + 1); }

        /// <summary>Every step done: the battle ends as a win (so its replay can be watched) and the closing popup comes up.</summary>
        private void Finish()
        {
            done = true;
            sim.PlayersAlwaysDodge = false;
            sim.NoDodges = false;
            sim.HoldEnemies = true;
            sim.FinishBattle(BattleOutcome.PlayerVictory);
            Hold(false);
            if (Orders != null) Orders.Suspended = true;
        }

        /// <summary>A try at the step's scripted part: its enemy orders given, the watched attack not seen yet.</summary>
        private void BeginTry(TutorialStep step)
        {
            attackerId = null; resolvedClock = -1f; projectileOut = false; hitLanded = false; blockedHit = false;
            transcendedThisTry = false; handedOver = false;
            locked = false;
            stepStartSim = sim.Now;
            foreach (var order in step.EnemyOrders) Give(order);
        }

        /// <summary>The scripted attack got through (or wasn't met as asked): everyone back on their feet, and it comes again.</summary>
        private void Retry()
        {
            var step = Current;
            if (step == null || done) return;
            retried = true;
            collapsed = false;
            sim.DevRestoreTeam(Team.Player);
            sim.DevRestoreTeam(Team.Enemy);   // cooldowns too: the attack can come again at once
            BeginTry(step);
            Director.PlayUntil(sim.Now);
            if (Orders != null) Orders.State.Reconsider();
        }

        /// <summary>Freeze the battle for a popup that waits to be read, or let it run.</summary>
        private void Hold(bool hold)
        {
            Director.Paused = hold;
            if (Orders != null) Orders.Suspended = hold;
        }

        /// <summary>Count of 'spawn.Unit' around its position, a couple of metres apart: enemies, or new squad members.</summary>
        private void Place(TutorialSpawn spawn)
        {
            if (spawn == null || spawn.Unit == null) return;
            int n = Mathf.Max(1, spawn.Count);
            Vector3 at = spawn.Position, side = Vector3.right;
            var lead = FirstOfSquad(null);
            if (spawn.AwayFromSquad > 0f && lead != null)
            {
                // Straight out from Position through the squad's lead (straight back, toward the camera's usual side, when it stands on Position).
                Vector3 out_ = Flat(lead.Position - spawn.Position);
                out_ = out_.sqrMagnitude > 0.25f ? out_.normalized : Vector3.back;
                at = Flat(lead.Position) + out_ * spawn.AwayFromSquad + Vector3.up * spawn.Position.y;
                side = new Vector3(out_.z, 0f, -out_.x);
            }
            else if (spawn.RelativeToSquad && lead != null) at += Flat(lead.Position);
            for (int k = 0; k < n; k++)
            {
                float offset = (k - (n - 1) / 2f) * 2.5f;
                Vector3 p = at + side * offset;
                if (!spawn.Squad) { sim.SpawnUnitNow(spawn.Unit, Team.Enemy, p); continue; }
                int before = sim.State.Units.Count;
                sim.SpawnUnitNow(spawn.Unit, Team.Player, p, spawn.Abilities.Where(a => a != null).ToList());
                if (sim.State.Units.Count > before) classOf[sim.State.Units[sim.State.Units.Count - 1].Id] = spawn.Unit;
            }
        }

        /// <summary>A step's cover, put down where it says.</summary>
        private void PlaceCover(TutorialCover c)
        {
            if (c == null) return;
            Vector3 center, along;
            switch (c.Place)
            {
                case TutorialCoverPlace.BesideSquad:
                {
                    var lead = FirstOfSquad(null);
                    if (lead == null) return;
                    var enemy = c.Facing != null ? FirstOfClass(c.Facing, Team.Enemy) : sim.State.Units.FirstOrDefault(u => u.Team == Team.Enemy && u.IsAlive);
                    Vector3 toward = enemy != null ? Flat(enemy.Position - lead.Position) : Vector3.forward;
                    toward = toward.sqrMagnitude > 1e-4f ? toward.normalized : Vector3.forward;
                    Vector3 right = new Vector3(toward.z, 0f, -toward.x);
                    center = lead.Position + toward * c.Forward + right * c.Side;
                    along = right;
                    break;
                }
                case TutorialCoverPlace.NearSquad:
                {
                    var lead = FirstOfSquad(null);
                    center = c.Position + (lead != null ? Flat(lead.Position) : Vector3.zero);
                    along = Along(c.Yaw);
                    break;
                }
                default:
                    center = c.Position;
                    along = Along(c.Yaw);
                    break;
            }
            sim.Walls.PlaceCover(center, along, c.Length, c.Height, c.Thickness);
        }

        private static Vector3 Along(float yaw) { float r = yaw * Mathf.Deg2Rad; return new Vector3(Mathf.Cos(r), 0f, -Mathf.Sin(r)); }   // 0: along X, turning like a map piece's Yaw
        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>One scripted enemy order, given now (a held enemy carries it out when it is next free).</summary>
        private void Give(TutorialOrder order)
        {
            if (order == null || order.Unit == null) return;
            var unit = FirstOfClass(order.Unit, Team.Enemy);
            var target = FirstOfSquad(order.Target);
            if (unit == null || target == null) return;
            switch (order.Kind)
            {
                case TutorialOrderKind.DashAway:
                {
                    var dash = unit.Actions.FirstOrDefault(a => a != null && a.BehaviorId == "dash");
                    if (dash == null) { Debug.LogWarning("Tutorial: " + unit.DisplayName + " has no dash to dash away with."); return; }
                    Vector3 away = Flat(unit.Position - target.Position);
                    away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.forward;
                    sim.SubmitCommand(UnitCommand.UseActionAt(unit.Id, dash, target.Position + away * order.Distance));
                    break;
                }
                default:
                {
                    var def = order.Ability;
                    if (def == null) { Debug.LogWarning("Tutorial: an order for " + unit.DisplayName + " has no ability."); return; }
                    if (def.Targeting == TargetType.Position)
                    {
                        Vector3 back = Flat(unit.Position - target.Position);
                        Vector3 toUser = back.sqrMagnitude > 1e-4f ? back.normalized : Vector3.forward;
                        Vector3 aim = target.Position + toUser * Mathf.Min(order.AimShort, back.magnitude);
                        float range = unit.ActionStat(def, ActionStat.Range);
                        // A point out of reach: walk in first (a held enemy takes its scripted orders one after another, each once it is free).
                        if (def.Shape != AreaShape.Line && Vector3.Distance(Flat(unit.Position), Flat(aim)) > range - 0.2f)
                            sim.SubmitCommand(UnitCommand.MoveTo(unit.Id, aim + toUser * Mathf.Max(0.5f, range - 1f)));
                        sim.SubmitCommand(UnitCommand.UseActionAt(unit.Id, def, aim));
                    }
                    else sim.SubmitCommand(UnitCommand.UseActionWhenInRange(unit.Id, def, target.Id));   // out of reach: it closes in first
                    break;
                }
            }
        }

        /// <summary>The goal happened once more: on to the next step once it has happened Count times.</summary>
        private void Count(int times = 1)
        {
            var step = Current;
            if (step == null || done) return;
            progress += times;
            if (progress >= Mathf.Max(1, step.Count)) NextStep();
            else locked = false;   // once more: the squad's turns are back
        }

        // ------------------------------------------------------------------ units

        private Unit FirstOfClass(UnitDefinition def, Team? team = null)
        {
            if (sim == null || def == null) return null;
            return sim.State.Units.FirstOrDefault(u => u.IsAlive && (!team.HasValue || u.Team == team.Value) && u.Definition == def);
        }

        /// <summary>The first squad member standing of 'classFilter' (as UnitClass filters: id, asset or display name; empty: any).</summary>
        private Unit FirstOfSquad(string classFilter)
        {
            if (sim == null) return null;
            return sim.State.Units.FirstOrDefault(u => u.IsAlive && u.Team == Team.Player && ClassIs(u.Id, classFilter));
        }

        private bool ClassIs(string unitId, string want)
        {
            if (string.IsNullOrEmpty(want)) return true;
            UnitDefinition def;
            if (!classOf.TryGetValue(unitId ?? "", out def) || def == null) return false;
            want = want.Trim();
            return string.Equals(def.Id, want, System.StringComparison.OrdinalIgnoreCase) || string.Equals(def.name, want, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(def.DisplayName, want, System.StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------ order tiles and turns (PlayerOrdersUI, OrderInputState)

        private TileAccess TileFor(Unit unit, string id)
        {
            if (!Running || unit == null || unit.Team != Team.Player || id == null) return TileAccess.Shown;
            if (!revealed.Contains("*") && !revealed.Contains(id)) return TileAccess.Hidden;
            return TileAccess.Shown;
        }

        private bool PulseFor(Unit unit, string id)
        {
            if (!Running || done || unit == null || unit.Team != Team.Player || id == null) return false;
            return pulsing.Contains(id) || highlighted.Contains(id) || (pulseAllNew && !revealedBefore.Contains(id));
        }

        /// <summary>
        /// AutoWait: while the step's scripted attack is still to come, a squad member's turn is a short wait the player never
        /// sees; it is handed over as the attack starts winding up (UntilWindup), AutoWaitLead seconds before it lands
        /// (UntilLanding), or not at all while the step is up (Through: a dodge's dash is still the player's).
        /// </summary>
        private UnitCommand AutoOrderFor(Unit u, string refused)
        {
            var step = Current;
            if (!Running || done || sim == null || step == null || u.Team != Team.Player) return null;
            if (Guided(step))
            {
                if (locked && refused != null && ClassIs(u.Id, step.UnitClass)) { locked = false; return null; }   // the step's order was refused: the player sees why and tries again
                if (locked && sim.Now - lockedAt > LockGiveUp) locked = false;   // whatever it was waiting for isn't coming: don't stall the battle
                if (locked) return Auto(UnitCommand.Wait(u.Id, 0.25f));
                if (!ClassIs(u.Id, step.UnitClass)) return Auto(UnitCommand.Wait(u.Id, 0.25f));   // only the step's unit takes turns
            }
            if (step.AutoWait == TutorialAutoWait.None) return null;
            if (step.AutoWait == TutorialAutoWait.Through) return Auto(UnitCommand.Wait(u.Id, 0.25f));
            if (handedOver) return null;
            var attacker = sim.State.Units.FirstOrDefault(e => e.Team == Team.Enemy && e.IsAlive && e.Phase == UnitPhase.Windup && e.ActiveAction != null
                                                               && e.ActiveAction.Definition != null && e.ActiveAction.Definition.Id == step.AbilityId);
            if (attacker == null)
            {
                if (sim.Now - stepStartSim > AutoWaitGiveUp) { handedOver = true; return null; }   // it isn't coming: don't stall the battle
                return Auto(UnitCommand.Wait(u.Id, 0.1f));
            }
            if (step.AutoWait == TutorialAutoWait.UntilLanding)
            {
                float left = attacker.PhaseEndsAt - sim.Now - step.AutoWaitLead;
                if (left > 0.02f) return Auto(UnitCommand.Wait(u.Id, left));
            }
            handedOver = true;
            return null;
        }

        /// <summary>A goal step that leads the squad through one order (not a Continue popup, not a FreeOrders one).</summary>
        private static bool Guided(TutorialStep step) { return step != null && !step.FreeOrders && step.Goal != TutorialGoal.Continue; }

        /// <summary>
        /// Is this order of the player's the one the step asks for? Then the squad waits from now until the step is judged.
        /// A watched attack's step takes any order but a Focus as the answer (it is judged either way, and a miss runs it again).
        /// </summary>
        private bool LocksStep(TutorialStep step, UnitCommand cmd)
        {
            if (!Guided(step) || !ClassMatches(cmd.UnitId)) return false;
            string actionId = cmd.Action != null ? cmd.Action.Id : null;
            switch (step.Goal)
            {
                case TutorialGoal.AvoidAttack:
                case TutorialGoal.BlockAttack:
                    return cmd.Type != CommandType.Wait;
                case TutorialGoal.Move:
                case TutorialGoal.MoveWithWaypoints:
                    return cmd.Type == CommandType.Move;
                case TutorialGoal.Focus:
                    return cmd.Type == CommandType.Wait && !cmd.NoFocus;
                case TutorialGoal.UseAbility:
                case TutorialGoal.HitEnemy:
                case TutorialGoal.Transcend:
                case TutorialGoal.VaultOnto:
                    return actionId != null && (step.Goal == TutorialGoal.VaultOnto ? actionId == "vault" : AbilityMatches(actionId));
                default:
                    return false;
            }
        }

        [Tooltip("Battle seconds the squad waits after giving a guided step's order before getting its turns back if the step hasn't moved on.")]
        public float LockGiveUp = 8f;

        private UnitCommand Auto(UnitCommand cmd)
        {
            cmd.NoFocus = true;   // a pause, not a Focus the player chose
            autoCommands.Add(cmd);
            return cmd;
        }

        // ------------------------------------------------------------------ watching

        private bool Is(TutorialGoal goal) { var s = Current; return s != null && !done && s.Goal == goal; }
        private bool Watching { get { return Is(TutorialGoal.AvoidAttack) || Is(TutorialGoal.BlockAttack); } }

        /// <summary>Does this squad unit's order count for the step (its UnitClass filter)?</summary>
        private bool ClassMatches(string unitId)
        {
            var step = Current;
            return step == null || ClassIs(unitId, step.UnitClass);
        }

        private bool AbilityMatches(string actionId)
        {
            var step = Current;
            return step == null || string.IsNullOrEmpty(step.AbilityId) || string.Equals(step.AbilityId.Trim(), actionId, System.StringComparison.OrdinalIgnoreCase);
        }

        private bool IsPlayer(string unitId) { var u = sim != null ? sim.GetUnit(unitId) : null; return u != null && u.Team == Team.Player; }
        private bool IsEnemy(string unitId) { var u = sim != null ? sim.GetUnit(unitId) : null; return u != null && u.Team == Team.Enemy; }

        private void OnCommand(UnitCommand cmd)
        {
            if (autoCommands.Remove(cmd)) return;   // a wait AutoOrderFor gave, not the player's order
            if (Running && checklistShown && cmd.FreeAim) Tick(TutorialCheckKind.WindupBuffer);
            if (!Running || done) return;
            if (!locked && IsPlayer(cmd.UnitId) && LocksStep(Current, cmd))
            {
                locked = true; lockedAt = sim.Now;   // from the squad's next turn on, it waits (AutoOrderFor)
            }
            if (!ClassMatches(cmd.UnitId)) return;
            if (cmd.Type == CommandType.Move)
            {
                if (Is(TutorialGoal.Move)) Count();
                else if (Is(TutorialGoal.MoveWithWaypoints) && cmd.Waypoints != null && cmd.Waypoints.Count > 0) Count();
            }
            if (cmd.Type == CommandType.Wait && !cmd.NoFocus && Is(TutorialGoal.Focus)) Count();
            // A confirmed plan sends all its orders in the same frame.
            if (frameOfOrders != Time.frameCount) { frameOfOrders = Time.frameCount; ordersThisFrame.Clear(); }
            int n;
            ordersThisFrame.TryGetValue(cmd.UnitId, out n);
            ordersThisFrame[cmd.UnitId] = ++n;
            if (n == 2 && Is(TutorialGoal.QueueOrders)) Count();
        }

        private void OnMoveCancelled(Unit u)
        {
            if (Running && Is(TutorialGoal.StopMove) && ClassMatches(u.Id)) Count();
        }

        private void OnEvent(TimelineEvent e)
        {
            if (!Running) return;
            switch (e.Type)
            {
                case Core.EventType.UnitSpawned:
                    if (IsEnemy(e.TargetId)) enemiesShown.Add(e.TargetId);
                    break;
                case Core.EventType.Death:
                    if (enemiesShown.Remove(e.TargetId) && !removed.Contains(e.TargetId) && Is(TutorialGoal.DefeatEnemies)) Count();
                    break;
                case Core.EventType.ActionStarted:
                {
                    if (!(e.Payload is ActionStartedInfo)) break;
                    var started = (ActionStartedInfo)e.Payload;
                    if (Watching && attackerId == null && IsEnemy(e.ActorId) && AbilityMatches(started.ActionId)) { attackerId = e.ActorId; break; }
                    if (!IsPlayer(e.ActorId)) break;
                    if (started.Transcended) transcendedThisTry = true;
                    if (!ClassMatches(e.ActorId)) break;
                    if (started.ActionId == "wait" || started.ActionId == "idle") break;   // Focus and pauses log as actions too
                    if (!AbilityMatches(started.ActionId)) break;
                    if (Is(TutorialGoal.UseAbility)) Count();
                    else if (Is(TutorialGoal.Transcend) && started.Transcended) Count();
                    break;
                }
                case Core.EventType.ActionResolved:
                    if (Watching && e.ActorId == attackerId && resolvedClock < 0f && e.Payload is ActionResolvedInfo && AbilityMatches(((ActionResolvedInfo)e.Payload).ActionId))
                        resolvedClock = Director.PlaybackClock;
                    break;
                case Core.EventType.ActionInterrupted:
                    if (Watching && e.ActorId == attackerId && resolvedClock < 0f) resolvedClock = Director.PlaybackClock;   // nothing lands
                    break;
                case Core.EventType.ProjectileLaunched:
                    if (Watching && e.ActorId == attackerId && e.Payload is ProjectilePath && AbilityMatches(((ProjectilePath)e.Payload).ActionId)) { projectileOut = true; projectileSince = Director.PlaybackClock; }
                    break;
                case Core.EventType.ProjectileEnded:
                    if (Watching && e.ActorId == attackerId && e.Payload is ProjectilePath && AbilityMatches(((ProjectilePath)e.Payload).ActionId)) projectileOut = false;
                    break;
                case Core.EventType.Damage:
                {
                    if (!(e.Payload is DamageInfo)) break;
                    var hit = (DamageInfo)e.Payload;
                    if (Watching && IsEnemy(e.ActorId) && IsPlayer(e.TargetId) && AbilityMatches(hit.ActionId))
                    {
                        // Into a guard: some of it blocked. A Transcended Block stops all of it (and its strain), so it hurts nobody.
                        bool guarded = hit.BlockedAmount > 0.01f;
                        if (Is(TutorialGoal.BlockAttack)) { if (guarded) blockedHit = true; else hitLanded = true; }
                        else if (!(guarded && hit.Amount <= 0.01f && !hit.CausedUnravel)) hitLanded = true;
                        break;
                    }
                    if (!IsPlayer(e.ActorId) || !IsEnemy(e.TargetId) || !ClassMatches(e.ActorId)) break;
                    if (hit.Amount > 0f && AbilityMatches(hit.ActionId) && Is(TutorialGoal.HitEnemy)) Count();
                    break;
                }
                case Core.EventType.Dodge:
                    if (IsPlayer(e.TargetId)) justDodged.Add(e.TargetId);
                    break;
                case Core.EventType.Dash:
                    if (e.Payload is DashInfo && !((DashInfo)e.Payload).Forced && !((DashInfo)e.Payload).Step && justDodged.Remove(e.ActorId) && ClassMatches(e.ActorId) && Is(TutorialGoal.DodgeDash)) Count();
                    break;
                case Core.EventType.Landed:
                {
                    if (!Is(TutorialGoal.VaultOnto) || !IsPlayer(e.ActorId) || !ClassMatches(e.ActorId)) break;
                    var u = sim.GetUnit(e.ActorId);
                    if (u != null && u.Position.y >= Amount(Current, 1f) - 0.3f) Count();
                    else locked = false;   // came down short of it: try again
                    break;
                }
                case Core.EventType.QueuedActionChanged:
                    if (e.TargetId != null && IsPlayer(e.ActorId) && ClassMatches(e.ActorId) && Is(TutorialGoal.ChaseOrQueue)) Count();
                    break;
            }
        }

        /// <summary>
        /// The watched attack's outcome, once it is over as playback shows it: a hit through no guard (or, for BlockAttack, no
        /// hit into a guard; for MustTranscend, no Transcended answer) runs the step again; otherwise the goal is met.
        /// </summary>
        private void JudgeAttack(TutorialStep step)
        {
            if (hitLanded) { Retry(); return; }
            if (resolvedClock < 0f) return;
            if (projectileOut && Director.PlaybackClock - projectileSince < 6f) return;   // still flying: wait for where it ends
            if (Director.PlaybackClock - resolvedClock < SettleSeconds) return;   // its hits come with it
            bool met = step.Goal == TutorialGoal.BlockAttack ? blockedHit : !step.MustTranscend || transcendedThisTry;
            if (met) Count();
            else Retry();
        }

        private void Update()
        {
            if (waitingForClick && GameInput.Take(GameInput.UI.Submit)) Submit();   // first in the frame (DefaultExecutionOrder): the orders' Confirm doesn't see it
            if (!Running || sim == null) return;
            UpdateChecklist();
            if (done) return;
            var step = Current;
            if (step == null) return;
            if (Orders != null && Orders.HoveredTile != null) { pulsing.Remove(Orders.HoveredTile); highlighted.Remove(Orders.HoveredTile); }
            switch (step.Goal)
            {
                case TutorialGoal.PressKey:
                    if (GameInput.Take(GameInput.Find(step.Action))) Count();
                    break;
                case TutorialGoal.PanCamera:
                    if (CameraRig == null || CameraRig.PannedByInput - panAt >= Amount(step, 4f)) NextStep();
                    break;
                case TutorialGoal.RotateCamera:
                    if (CameraRig == null || CameraRig.RotatedByInput - rotateAt >= Amount(step, 45f)) NextStep();
                    break;
                case TutorialGoal.ZoomCamera:
                    if (CameraRig == null || CameraRig.ZoomedByInput - zoomAt >= Amount(step, 2f)) NextStep();
                    break;
                case TutorialGoal.Wait:
                    if (Director.PlaybackClock - stepStartClock >= Amount(step, 2f)) NextStep();
                    break;
                case TutorialGoal.DefeatAllEnemies:
                    // Every enemy down, as the battle shows it and in the simulation (one just placed has not shown up yet).
                    if (enemiesShown.Count == 0 && !sim.State.Units.Exists(u => u.Team == Team.Enemy && u.IsAlive)) NextStep();
                    break;
                case TutorialGoal.AvoidAttack:
                case TutorialGoal.BlockAttack:
                    JudgeAttack(step);
                    break;
            }
        }

        private static float Amount(TutorialStep step, float fallback) { return step.Amount > 0f ? step.Amount : fallback; }

        // ------------------------------------------------------------------ the checklist

        private void UpdateChecklist()
        {
            if (!checklistShown) return;
            if (TacticalView.On) Tick(TutorialCheckKind.TacticalView);
            if (Orders != null && Orders.Predicting) Tick(TutorialCheckKind.Prediction);
        }

        private void Tick(TutorialCheckKind kind)
        {
            for (int i = 0; i < checks.Length && i < tutorial.Checklist.Count; i++)
                if (tutorial.Checklist[i] != null && tutorial.Checklist[i].Kind == kind) checks[i] = true;
        }

        // ------------------------------------------------------------------ text

        /// <summary>
        /// The text with its keys filled in as they are bound now: {key:Map/Action} (a GameControls action) and {ability:id}
        /// (the key of the first squad member's slot holding that ability; Dash, Vault and the guard (Block) have keys of their own).
        /// </summary>
        private string Fill(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('{') < 0) return text;
            var sb = new System.Text.StringBuilder();
            int i = 0;
            while (i < text.Length)
            {
                int open = text.IndexOf('{', i);
                int close = open >= 0 ? text.IndexOf('}', open) : -1;
                if (open < 0 || close < 0) { sb.Append(text, i, text.Length - i); break; }
                sb.Append(text, i, open - i);
                string token = text.Substring(open + 1, close - open - 1);
                string key = KeyFor(token);
                sb.Append(key ?? text.Substring(open, close - open + 1));
                i = close + 1;
            }
            return sb.ToString();
        }

        private string KeyFor(string token)
        {
            int colon = token.IndexOf(':');
            if (colon < 0) return null;
            string kind = token.Substring(0, colon).Trim(), what = token.Substring(colon + 1).Trim();
            if (kind == "key")
            {
                var action = GameInput.Find(what);
                return action != null ? GameInput.DisplayFirst(action) : null;
            }
            if (kind != "ability" || sim == null) return null;
            foreach (var u in sim.State.Units)
            {
                if (u.Team != Team.Player || !u.IsAlive) continue;
                if (what == "dash" && OrderInputState.DashOf(u) != null) return GameInput.DisplayFirst(GameInput.Orders.Dash);
                if (what == "vault" && u.VaultAction() != null) return GameInput.DisplayFirst(GameInput.Orders.Vault);
                var guard = OrderInputState.GuardOf(u);
                if (guard != null && (what == "block" || what == guard.Id)) return GameInput.DisplayFirst(GameInput.Orders.Block);
                var slots = OrderInputState.Slots(u);
                int s = slots.FindIndex(a => a != null && a.Id == what);
                if (s < 0) continue;
                var slotKey = GameInput.AbilitySlot(s);
                return slotKey != null ? GameInput.DisplayFirst(slotKey) : null;
            }
            return null;
        }

        // ------------------------------------------------------------------ the popup (UI Toolkit: Assets/UI/Tutorial, inside the orders document)

        private VisualElement uiRoot, layer, popup, checklist, checkRows;
        private Label titleLabel, retryLabel, textLabel, countLabel, checklistTitle;
        private Button nextButton, gotItButton, showButton, skipButton, exitButton;
        private readonly List<VisualElement> checkRowsShown = new List<VisualElement>();
        private bool waitingForClick;   // Enter does what the popup's main button does

        private UIDocument Doc { get { return Document != null ? Document : Orders != null ? Orders.Document : null; } }

        private bool Ready()
        {
            var doc = Doc;
            if (doc == null) return false;
            var r = doc.rootVisualElement;
            if (r == null) return false;
            if (r == uiRoot && popup != null) return true;
            layer = r.Q("tutorialLayer");
            if (layer == null) return false;
            uiRoot = r;
            popup = layer.Q("tutorialPopup");
            checklist = layer.Q("tutorialChecklist");
            checkRows = layer.Q("tutorialChecklistRows");
            titleLabel = layer.Q<Label>("tutorialTitle");
            retryLabel = layer.Q<Label>("tutorialRetry");
            textLabel = layer.Q<Label>("tutorialText");
            countLabel = layer.Q<Label>("tutorialCount");
            checklistTitle = layer.Q<Label>("tutorialChecklistTitle");
            nextButton = layer.Q<Button>("tutorialNext");
            gotItButton = layer.Q<Button>("tutorialGotIt");
            showButton = layer.Q<Button>("tutorialShow");
            skipButton = layer.Q<Button>("tutorialSkip");
            exitButton = layer.Q<Button>("tutorialExit");
            foreach (var l in new[] { titleLabel, retryLabel, textLabel, countLabel }) l.enableRichText = true;
            nextButton.clicked += Submit;
            gotItButton.clicked += () => collapsed = true;
            showButton.clicked += () => collapsed = false;
            skipButton.clicked += () => { if (Running && !done) NextStep(); };
            exitButton.clicked += Exit;
            checkRowsShown.Clear();
            checkRows.Clear();
            UiPointer.Register(r.panel);
            return true;
        }

        /// <summary>The popup's main button (or Enter): the next step, or leaving once every step is done.</summary>
        private void Submit()
        {
            if (!Running) return;
            if (done) Exit();
            else if (Current != null && Current.Goal == TutorialGoal.Continue) NextStep();
        }

        private void LateUpdate()
        {
            if (!Ready()) { waitingForClick = false; return; }
            bool shown = Running && sim != null && !UiModal.Open && !UiDeclutter.On;   // Alt hides it with the rest of the interface
            UiSpace.Show(layer, shown);
            if (!shown) { waitingForClick = false; return; }
            var step = Current;
            if (step == null && !done) { UiSpace.Show(layer, false); waitingForClick = false; return; }
            bool waitsForClick = done || step.Goal == TutorialGoal.Continue;
            bool small = !waitsForClick && collapsed;
            waitingForClick = waitsForClick;

            popup.EnableInClassList("tutorial-popup--collapsed", small);
            titleLabel.text = done ? tutorial.FinishedTitle : step.Title;
            string retry = !done && retried && !string.IsNullOrEmpty(step.RetryText) ? Fill(step.RetryText) : null;
            UiSpace.Show(retryLabel, !small && retry != null);
            if (retry != null) retryLabel.text = retry;
            UiSpace.Show(textLabel, !small);
            textLabel.text = Fill(done ? tutorial.FinishedText : step.Text);
            UiSpace.Show(countLabel, !small && !done);
            countLabel.text = string.Format(GameText.Get("tutorial.step_count", "Step {0} of {1}"), index + 1, tutorial.Steps.Count);

            UiSpace.Show(nextButton, waitsForClick);
            var submitKey = GameInput.DisplayFirst(GameInput.UI.Submit);
            nextButton.text = done ? (string.IsNullOrEmpty(tutorial.FinishedButton) ? GameText.Get("tutorial.finish", "Finish") : tutorial.FinishedButton)
                                   : GameText.Get("tutorial.next", "Next") + (string.IsNullOrEmpty(submitKey) ? "" : " (" + submitKey + ")");
            UiSpace.Show(gotItButton, !waitsForClick && !small);
            gotItButton.text = GameText.Get("tutorial.got_it", "Got it");
            UiSpace.Show(showButton, small);
            showButton.text = GameText.Get("tutorial.show", "Show");
            UiSpace.Show(skipButton, !waitsForClick && step.Skippable);
            skipButton.text = GameText.Get("tutorial.skip", "Skip");
            UiSpace.Show(exitButton, !done && !small);
            exitButton.text = GameText.Get("tutorial.exit", "Exit tutorial");

            Rect at = PlacePopup(done ? TutorialPlace.Side : small && step.Place == TutorialPlace.Center ? TutorialPlace.Side : step.Place);
            ShowChecklist(at);
        }

        /// <summary>Puts the popup where 'place' says (GUI units in, panel units out) and returns where it is (GUI units).</summary>
        private Rect PlacePopup(TutorialPlace place)
        {
            float toPanel = UiSpace.GuiToPanel(uiRoot);
            if (toPanel <= 0f) toPanel = 1f;
            float w = Mathf.Min(PopupWidth, UiScale.Width - 20f);
            float h = popup.resolvedStyle.height;
            h = float.IsNaN(h) ? 0f : h / toPanel;
            var rect = Place(place, w, h);
            popup.style.width = w * toPanel;
            popup.style.left = rect.x * toPanel;
            popup.style.top = rect.y * toPanel;
            return rect;
        }

        /// <summary>The checklist down the left edge, under the popup when that is on the left too, stopping above the battle log.</summary>
        private void ShowChecklist(Rect popupRect)
        {
            bool on = checklistShown && tutorial.Checklist.Count > 0;
            UiSpace.Show(checklist, on);
            if (!on) return;
            float toPanel = UiSpace.GuiToPanel(uiRoot);
            if (toPanel <= 0f) toPanel = 1f;
            float y = popupRect.x < UiScale.Width / 3f ? popupRect.yMax + 10f : 160f;
            float bottom = UiScale.Height - PlayerOrdersUI.BottomReserved - 8f;
            if (BattleHUD.LogRect.height > 0f) bottom = Mathf.Min(bottom, BattleHUD.LogRect.y - 8f);
            checklist.style.top = y * toPanel;
            checklist.style.width = Mathf.Min(ChecklistWidth, UiScale.Width - 20f) * toPanel;
            checklist.style.maxHeight = Mathf.Max(0f, bottom - y) * toPanel;
            checklistTitle.text = tutorial.ChecklistTitle ?? "";
            UiSpace.Show(checklistTitle, !string.IsNullOrEmpty(tutorial.ChecklistTitle));

            while (checkRowsShown.Count < tutorial.Checklist.Count)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("tutorial-check");
                var box = new VisualElement { pickingMode = PickingMode.Ignore };
                box.AddToClassList("tutorial-check__box");
                var body = new VisualElement { pickingMode = PickingMode.Ignore };
                body.AddToClassList("tutorial-check__body");
                var t = new Label { name = "title", pickingMode = PickingMode.Ignore, enableRichText = true };
                t.AddToClassList("tutorial-check__title");
                var x = new Label { name = "text", pickingMode = PickingMode.Ignore, enableRichText = true };
                x.AddToClassList("tutorial-check__text");
                body.Add(t); body.Add(x);
                row.Add(box); row.Add(body);
                checkRows.Add(row);
                checkRowsShown.Add(row);
            }
            for (int i = 0; i < checkRowsShown.Count; i++)
            {
                var c = i < tutorial.Checklist.Count ? tutorial.Checklist[i] : null;
                var row = checkRowsShown[i];
                UiSpace.Show(row, c != null);
                if (c == null) continue;
                row.EnableInClassList("tutorial-check--done", i < checks.Length && checks[i]);
                row.Q<Label>("title").text = c.Title;
                row.Q<Label>("text").text = Fill(c.Text);
            }
        }

        /// <summary>
        /// Where the popup goes (GUI units): Side and Left sit top left, above the battle log and the unit panel, Right under the
        /// controls list's corner, Top below the timeline, Center in the middle. Always on screen.
        /// </summary>
        private Rect Place(TutorialPlace place, float w, float h)
        {
            float W = UiScale.Width, H = UiScale.Height;
            float bottom = H - PlayerOrdersUI.BottomReserved - 8f;
            if (UnitPanel.ScreenRect.height > 0f && (place == TutorialPlace.Left || place == TutorialPlace.Side)) bottom = Mathf.Min(bottom, UnitPanel.ScreenRect.y - 8f);
            if (BattleHUD.LogRect.height > 0f && (place == TutorialPlace.Left || place == TutorialPlace.Side)) bottom = Mathf.Min(bottom, BattleHUD.LogRect.y - 8f);
            float x, y;
            switch (place)
            {
                case TutorialPlace.Center: x = (W - w) / 2f; y = (H - h) / 2f; break;
                case TutorialPlace.Right: x = W - w - 10f; y = 200f; break;
                case TutorialPlace.Top: x = (W - w) / 2f; y = 190f; break;
                default: x = 10f; y = 160f; break;   // Side and Left: top left, clear of the timeline
            }
            if (y + h > bottom) y = Mathf.Max(4f, bottom - h);
            return new Rect(Mathf.Clamp(x, 4f, Mathf.Max(4f, W - w - 4f)), Mathf.Clamp(y, 4f, Mathf.Max(4f, H - h - 4f)), w, h);
        }
    }
}
