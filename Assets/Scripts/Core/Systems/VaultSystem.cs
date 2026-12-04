using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>How fast a VaultArc is flown along the way. Leap: off at full speed, slower and slower up to its highest point, then
    /// faster and faster down. Rise: faster, then slower to a stop at its end. Crash: from a stop, faster and faster to its end.</summary>
    public enum ArcEase { Steady, Leap, Rise, Crash }

    /// <summary>The way a leap flies (a vault, Crash Down): a Bezier curve from From to To, pulled toward Control. The simulation, the
    /// previews and the views all read it from here.</summary>
    public struct VaultArc
    {
        public Vector3 From, Control, To;
        public float Seconds;
        public ArcEase Ease;
        public float Slow;   // Leap: how much it slows down for its highest point (0: not at all, 1: to a stop)

        /// <summary>Where it is at k (0..1) of its time.</summary>
        public Vector3 At(float k) { k = Eased(k); float j = 1f - k; return From * (j * j) + Control * (2f * j * k) + To * (k * k); }

        private float Eased(float k)
        {
            switch (Ease)
            {
                case ArcEase.Leap:
                {
                    float top = From.y - 2f * Control.y + To.y;   // where the curve is highest
                    top = Mathf.Abs(top) > 1e-4f ? Mathf.Clamp((From.y - Control.y) / top, 0.1f, 0.9f) : 0.5f;
                    if (k < top) { float s = k / top; return top * (s + Slow * s * (1f - s)); }
                    float t = (k - top) / (1f - top);
                    return top + (1f - top) * (t - Slow * t * (1f - t));
                }
                case ArcEase.Rise: return k * k * (3f - 2f * k);
                case ArcEase.Crash: return Mathf.Pow(k, 1.5f);
                default: return k;
            }
        }

        /// <summary>Up from 'from' to 'top', its highest point, levelling out there.</summary>
        public static VaultArc Rise(Vector3 from, Vector3 top, float seconds)
        {
            return new VaultArc { From = from, Control = TerrainMap.Level(Vector3.Lerp(from, top, 2f / 3f), top.y), To = top, Seconds = seconds, Ease = ArcEase.Rise };
        }

        /// <summary>On from 'top', its highest point, over and down onto 'to', landing straight down.</summary>
        public static VaultArc Crash(Vector3 top, Vector3 to, float seconds)
        {
            return new VaultArc { From = top, Control = TerrainMap.Level(to, top.y), To = to, Seconds = seconds, Ease = ArcEase.Crash };
        }
    }

    /// <summary>A unit leapt (EventType.Vault). Recovery: how long it recovers once it lands.</summary>
    public struct VaultInfo { public VaultArc Arc; public float Recovery; }

    /// <summary>
    /// In the air on a vault (VaultSystem): it can't be given orders up there. From, To, Start and DropAt (the landing) are
    /// LiftState's. Anything that knocks it out of the air drops it where it is.
    /// </summary>
    public class VaultState : LiftState
    {
        public VaultArc Arc;
        public float Recovery;
        public UnitCommand Next;   // the attack it vaulted for (VaultSystem.At): it starts as soon as its target is in reach, else after the landing
    }

    /// <summary>Landed from a vault: it recovers until Until, whatever else it recovers from meanwhile (the longer one counts), then
    /// carries out Next.</summary>
    public class LandedState : ControlState
    {
        public float Until;
        public UnitCommand Next;
    }

    /// <summary>
    /// Vaults, owned by the battle (BattleSimulation.Vaults): the leap every unit can make onto ledges and across gaps (the universal
    /// Vault), also taken by itself to get a melee attack to a target that can't be reached on foot.
    /// </summary>
    public sealed class VaultSystem
    {
        private readonly BattleSimulation sim;
        private VaultRules Rules { get { return sim.Rules.Vaults; } }

        internal VaultSystem(BattleSimulation sim) { this.sim = sim; }

        // ------------------------------------------------------------------ planning one

        /// <summary>The leap 'u' would make from 'from' to the walkable point nearest 'aim'. 'at': a unit it aims at: the curve goes
        /// straight for it (through where it is now, up in the air), and lands beside (or under) it.</summary>
        public VaultArc Plan(Unit u, Vector3 from, Vector3 aim, Unit at = null)
        {
            var arc = new VaultArc { From = from, Ease = ArcEase.Leap, Slow = Mathf.Clamp01(Rules.ApexSlowdown) };
            bool high = at != null && sim.HangsInAir(at);
            if (at != null) aim = BesideTarget(u, from, at);
            Vector3 to = sim.Terrain.OnGround(sim.WalkablePointNear(aim, from));
            arc.To = sim.Terrain.OnGround(sim.FreeSpotNear(u, to, to, false));

            Vector3 d = arc.To - from; d.y = 0f;
            float top = Mathf.Max(from.y, arc.To.y);
            for (float k = 0.1f; k < 1f; k += 0.1f) top = Mathf.Max(top, sim.Terrain.TopAt(from.x + d.x * k, from.z + d.z * k));
            float apex = top + Rules.ApexClearance + Rules.ApexPerMeter * d.magnitude;
            if (high) apex = Mathf.Max(top + 0.5f, at.Position.y);
            // The control height that puts the curve's highest point at 'apex'.
            float h = apex - from.y;
            float control = from.y + h + Mathf.Sqrt(Mathf.Max(0f, h * h + h * (from.y - arc.To.y)));
            // Pulled toward the landing: fast off the ground, slower across its top.
            float lean = high ? 1f : 0.5f + 0.5f * Mathf.Clamp01(Rules.Impulse);
            arc.Control = new Vector3(from.x + d.x * lean, control, from.z + d.z * lean);

            float length = 0f;
            Vector3 last = from;
            for (int i = 1; i <= 8; i++) { Vector3 p = arc.At(i / 8f); length += Vector3.Distance(last, p); last = p; }
            arc.Seconds = Mathf.Max(Rules.MinSeconds, length / Mathf.Max(0.1f, u.Stat(StatId.VaultSpeed, Rules.Speed)));
            return arc;
        }

        private Vector3 BesideTarget(Unit u, Vector3 from, Unit at)
        {
            Vector3 under = sim.HangsInAir(at) ? sim.Terrain.OnGround(at.Position) : sim.LandingPoint(at);
            Vector3 back = from - under; back.y = 0f;
            if (back.sqrMagnitude < 1e-4f) return under;
            Vector3 spot = sim.Terrain.OnGround(under + back.normalized * (u.BodyRadius + at.BodyRadius + BattleSimulation.StandingGap + 0.05f));
            return Mathf.Abs(spot.y - under.y) <= TerrainMap.LowLedge ? spot : under;   // not short of the ledge it stands on
        }

        /// <summary>Does nothing but open air (no wall, no cover) lie along it?</summary>
        public bool IsClear(Unit u, VaultArc arc)
        {
            Vector3 up = Vector3.up * u.BodyHeight * 0.5f, last = arc.From + up;
            for (int i = 1; i <= 8; i++)
            {
                Vector3 p = arc.At(i / 8f) + up;
                if (sim.CoverBlocks(last, p)) return false;
                last = p;
            }
            return true;
        }

        /// <summary>Seconds from the order until 'u' has vaulted along 'arc' and recovered (its windup and recovery included).</summary>
        public float TotalSeconds(Unit u, ActionDefinition vault, VaultArc arc) { return sim.WindupOf(u, vault) + arc.Seconds + RecoveryOf(u, vault); }

        private static float RecoveryOf(Unit u, ActionDefinition vault) { return u.ActionStat(vault, ActionStat.Recovery) / u.EffectiveActionSpeed(); }

        // ------------------------------------------------------------------ the leap

        internal void Start(ActionInstance a)
        {
            var u = a.Actor;
            if (!u.IsAlive || u.IsLifted || u.FallLandAt >= 0f) return;
            var at = a.Then != null ? sim.GetUnit(a.TargetUnitId) : null;
            if (at != null && !at.IsAlive) at = null;
            Vector3 aim = a.TargetPos, d = aim - u.Position; d.y = 0f;
            float range = u.RangeOf(a.Definition);
            if (d.magnitude > range) aim = sim.Terrain.NearestFloor(u.Position + d.normalized * range + Vector3.up * (aim.y - u.Position.y));   // moved off since it was ordered
            u.GlideEnd = -1f;
            var arc = Plan(u, u.Position, aim, at);
            var v = u.AddState(new VaultState
            {
                From = arc.From, To = arc.To, Start = sim.Now, RiseEnd = sim.Now + arc.Seconds, DropAt = sim.Now + arc.Seconds, SourceId = u.Id,
                Arc = arc, Recovery = RecoveryOf(u, a.Definition), Next = a.Then,
            });
            sim.Emit(EventType.Vault, u.Id, at != null ? at.Id : null, new VaultInfo { Arc = arc, Recovery = v.Recovery });
        }

        internal void Tick(VaultState v)
        {
            var u = v.Unit;
            u.Position = v.Arc.At(Mathf.Clamp01((sim.Now - v.Start) / Mathf.Max(1e-4f, v.DropAt - v.Start)));
            if (sim.Now + 1e-4f < v.DropAt) return;
            u.RemoveState(v);
            u.Position = v.To;
            float until = sim.Now + v.Recovery;
            sim.Emit(EventType.Landed, u.Id, null, v.Recovery);
            sim.SettleOutOfBodies(u);
            u.AddState(new LandedState { Until = until, Next = v.Next });
            if (u.Phase != UnitPhase.Ready && (u.Phase != UnitPhase.Recovery || u.PhaseEndsAt >= until)) return;   // busy: what it is doing ends no sooner than this (RecoveredBy)
            u.Phase = UnitPhase.Recovery;
            u.PhaseEndsAt = until;
            u.Waiting = false;
        }

        /// <summary>When a recovery of 'u' that would end at 'end' does: a landing's that lasts longer counts instead.</summary>
        internal float RecoveredBy(Unit u, float end)
        {
            var l = u.GetState<LandedState>();
            return l != null ? Mathf.Max(end, l.Until) : end;
        }

        /// <summary>Knocked out of the air: it falls straight down from where it is.</summary>
        internal bool Break(Unit u, Unit source)
        {
            var v = u.Vault;
            if (v == null) return false;
            u.RemoveState(v);
            if (v.Next != null) Forget(u);
            Vector3 ground = sim.Terrain.OnGround(sim.WalkablePointNear(sim.Terrain.OnGround(u.Position)));
            Vector3 landing = sim.Terrain.OnGround(sim.FreeSpotNear(u, ground, ground, false));
            sim.StartFall(u, landing, u.Position.y - landing.y, 0f, source, true);
            return true;
        }

        // ------------------------------------------------------------------ orders around it

        /// <summary>The order 'u' had waiting for the end of its vault is off, or under way.</summary>
        internal void Forget(Unit u) { sim.Emit(EventType.QueuedActionChanged, u.Id, null, new QueuedActionInfo()); }

        /// <summary>
        /// 'u' is ready for an order. In the air it gets none: only the attack it vaulted for starts there, once its target is in
        /// reach. Back on the ground, 'next' is that attack if it still waits.
        /// </summary>
        internal bool Holds(Unit u, out UnitCommand next)
        {
            next = null;
            var v = u.Vault;
            if (v != null)
            {
                var cmd = v.Next;
                if (cmd == null) return true;
                string reason;
                var target = sim.GetUnit(cmd.TargetUnitId);
                if (target == null || !target.IsAlive) { v.Next = null; Forget(u); return true; }
                var behavior = ActionBehaviors.Get(cmd.Action.BehaviorId);
                if (behavior.MovesUser || !sim.CanUse(u, cmd.Action, target, out reason) || !behavior.CanStart(sim, u, cmd, out reason)) return true;
                v.Next = null;
                Forget(u);
                sim.StartAction(u, cmd, behavior);
                return true;
            }
            var landed = u.GetState<LandedState>();
            if (landed == null) return false;
            if (sim.Now + 1e-4f < landed.Until) { u.Phase = UnitPhase.Recovery; u.PhaseEndsAt = landed.Until; return true; }   // what it was doing was cut short
            u.RemoveState(landed);
            next = landed.Next;
            if (next != null) Forget(u);
            return false;
        }

        /// <summary>Could 'u' vault at 'target' now, and how?</summary>
        public bool CanReach(Unit u, Unit target, out VaultArc arc, out string reason)
        {
            arc = new VaultArc();
            reason = "no path";
            var vault = u.VaultAction();
            if (vault == null || u.IsLifted) return false;
            Vector3 d = target.Position - u.Position; d.y = 0f;
            if (d.magnitude > u.RangeOf(vault)) { reason = "out of range"; return false; }
            if (!sim.CanAfford(u, vault, out reason)) return false;
            arc = Plan(u, u.Position, target.Position, target);
            var cmd = UnitCommand.UseActionAt(u.Id, vault, target.Position);
            cmd.TargetUnitId = target.Id;
            return ActionBehaviors.Get(vault.BehaviorId).CanStart(sim, u, cmd, out reason) && IsClear(u, arc);
        }

        /// <summary>
        /// Vault at 'target' to land 'then' (a melee ability) on it: it can't be reached on foot. The strike starts in the air, as soon
        /// as the target is in reach. False: 'u' has no vault to use, or the target is out of its reach too.
        /// </summary>
        internal bool At(Unit u, Unit target, UnitCommand then, out string reason)
        {
            reason = "no path";
            VaultArc arc;
            if (then.Vaulted || !CanReach(u, target, out arc, out reason)) return false;
            var vault = u.VaultAction();
            var cmd = UnitCommand.UseActionAt(u.Id, vault, target.Position);
            cmd.TargetUnitId = target.Id;
            var behavior = ActionBehaviors.Get(vault.BehaviorId);
            sim.ClearChase(u);
            sim.HaltWalk(u);
            sim.StartAction(u, cmd, behavior);
            then = then.Clone();
            then.Vaulted = true;
            if (u.ActiveAction != null && u.ActiveAction.Definition == vault) u.ActiveAction.Then = then;
            sim.Emit(EventType.QueuedActionChanged, u.Id, target.Id, new QueuedActionInfo { ActionId = then.Action.Id });
            return true;
        }

        /// <summary>Has an AI-played unit the strain to vault when it doesn't have to?</summary>
        public bool CanSpare(Unit u, ActionDefinition vault)
        {
            string why;
            return sim.CanAfford(u, vault, out why) && u.Strain + sim.StrainCostOf(u, vault) <= Rules.AiMaxStrain * u.MaxStrain;
        }

        /// <summary>The foe 'u' would be going at by moving to 'to': the one nearest to there, if that is nearer to it. Null: it isn't.</summary>
        private Unit ClosingOn(Unit u, Vector3 to)
        {
            Unit near = null;
            foreach (var e in sim.EnemiesOf(u)) if (near == null || BattleSimulation.FlatDistance(e.Position, to) < BattleSimulation.FlatDistance(near.Position, to)) near = e;
            return near != null && BattleSimulation.FlatDistance(near.Position, to) < BattleSimulation.FlatDistance(near.Position, u.Position) ? near : null;
        }

        /// <summary>Are enough others of 'u's side (VaultRules.AiPack) going at 'prey' for it to vault at it too? (No prey: it isn't attacking.)</summary>
        private bool HasPack(Unit u, Unit prey)
        {
            if (prey == null) return true;
            int others = 0;
            foreach (var o in sim.State.Units) if (o != u && o.IsAlive && o.Team == u.Team && GoesAt(o, prey)) others++;
            return others >= Rules.AiPack;
        }

        /// <summary>Is 'u' after 'prey' now: chasing it, or using an ability on it (recovering from one included)?</summary>
        private static bool GoesAt(Unit u, Unit prey)
        {
            if (u.Chase != null) return u.Chase.TargetUnitId == prey.Id;
            if (u.Vault != null && u.Vault.Next != null) return u.Vault.Next.TargetUnitId == prey.Id;
            return (u.Phase == UnitPhase.Windup || u.Phase == UnitPhase.Recovery || u.Phase == UnitPhase.Channeling) && u.LastActionTargetId == prey.Id;
        }

        /// <summary>
        /// The AI's order 'cmd' for 'u': would it do better to vault there? To a place that can't be walked to, or one it gets to well
        /// sooner that way, with strain to spare. An enemy that could walk at its prey only vaults at it along with others (HasPack). True: it is on its way.
        /// </summary>
        internal bool Takes(Unit u, UnitCommand cmd)
        {
            var vault = u.VaultAction();
            if (vault == null || (u.Phase != UnitPhase.Ready && u.Phase != UnitPhase.Moving) || u.IsLifted || u.Grapple != null || u.IsRooted) return false;
            Vector3 to;
            Unit target = null;
            if (cmd.Type == CommandType.Move) to = cmd.TargetPos;
            else if (cmd.Type == CommandType.Action && cmd.WaitForRange && cmd.Action != null && !cmd.Action.IsRanged && (target = sim.GetUnit(cmd.TargetUnitId)) != null) to = target.Position;
            else return false;
            string reason;
            if (target != null && (target.Vault != null || sim.CanUse(u, cmd.Action, target, out reason))) return false;
            Vector3 d = to - u.Position; d.y = 0f;
            if (d.magnitude > u.RangeOf(vault) || !CanSpare(u, vault)) return false;

            var path = new List<Vector3>();
            float walk = sim.PlanPath(u, u.Position, to, path) ? sim.MoveSeconds(u, path) : float.MaxValue;
            if (walk == float.MaxValue ? target != null : d.magnitude < Rules.AiMinDistance) return false;   // the chase vaults by itself
            float takes = sim.WindupOf(u, vault) + Plan(u, u.Position, to, target).Seconds + (target != null ? 0f : RecoveryOf(u, vault));   // it strikes from the air
            if (walk - takes < Rules.AiSecondsSaved) return false;
            if (walk < float.MaxValue && u.Team != Team.Player && !HasPack(u, target ?? ClosingOn(u, to))) return false;
            return target != null ? At(u, target, cmd, out reason) : sim.TryStartCommand(u, UnitCommand.UseActionAt(u.Id, vault, to), out reason);
        }
    }
}
