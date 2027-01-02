using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: Dashes, shoves, falls, jumps, and starting moves and actions (costs, windup statuses).</summary>
    public partial class BattleSimulation
    {
        // ------------------------------------------------------------------ dashes, shoves and pulls

        public bool IsGliding(Unit u) { return Now < u.GlideEnd; }

        private void AdvanceGlides()
        {
            List<Unit> arrived = null;
            foreach (var u in State.Units)
            {
                if (u.GlideEnd < 0f) continue;
                if (u.GlideFollowId != null) FollowGlideTarget(u);
                float k = u.GlideEnd > u.GlideStart ? Mathf.Clamp01((Now - u.GlideStart) / (u.GlideEnd - u.GlideStart)) : 1f;
                Vector3 p = Vector3.Lerp(u.GlideFrom, u.GlideTo, k);
                float ground = Terrain.HeightAt(TerrainMap.Level(p, u.Position.y));   // on the floor it is gliding along
                // A fall keeps its height a while, then drops faster and faster (never below the ground it is over).
                p.y = u.FallLandAt >= 0f ? Mathf.Max(ground, u.GlideFrom.y + (u.GlideTo.y - u.GlideFrom.y) * k * k) : u.IsFlyer ? Mathf.Max(Terrain.SolidAt(p.x, p.z), Flights.SlideHeight(u, k)) : ground;
                u.Position = p;
                if (k < 1f) continue;
                u.GlideEnd = -1f;
                u.GlideFollowId = null;
                if (u.FallLandAt >= 0f) Land(u);
                (arrived ?? (arrived = new List<Unit>())).Add(u);
            }
            // Once everyone is where they are now: two that slid together (a charge and who it pushes) land together.
            if (arrived != null) foreach (var u in arrived) SettleArrival(u);
        }

        /// <summary>A dash following a unit (FollowDuringGlide): if that unit has moved, aim the rest of it at where it is now,
        /// arriving when it would have. The views hear it as a new dash from here.</summary>
        private void FollowGlideTarget(Unit u)
        {
            var t = GetUnit(u.GlideFollowId);
            if (t == null || !t.IsAlive || u.FallLandAt >= 0f || Now >= u.GlideEnd) { u.GlideFollowId = null; return; }
            Vector3 want = Paths.ClampDash(t.Position, t.Position + u.GlideFollowOffset);
            float dx = want.x - u.GlideTo.x, dz = want.z - u.GlideTo.z;
            if (dx * dx + dz * dz < 0.05f * 0.05f) return;
            want = Terrain.OnGround(FreeSpotNear(u, want, t.Position, false));
            u.GlideFrom = u.Position;
            u.GlideTo = want;
            u.GlideStart = Now;
            Emit(EventType.Dash, u.Id, null, new DashInfo { From = u.Position, To = want, Duration = u.GlideEnd - Now });
        }

        /// <summary>
        /// Knock 'unit' into a fall toward 'landing' (on lower ground), 'drop' meters down. 'leadSeconds' of sideways
        /// travel come first (a shove off a ledge); the drop itself takes sqrt(2h/g). The unit is stunned through the fall
        /// (Block doesn't help) and takes fall damage when it lands (see Land).
        /// </summary>
        /// speed / damageMult: a thrown-down fall (SlamToGround) is that many times as fast and as damaging.
        internal void StartFall(Unit unit, Vector3 landing, float drop, float leadSeconds, Unit source, bool fromJump, float speed = 1f, float damageMult = 1f)
        {
            drop = Mathf.Max(0f, drop);
            float seconds = Mathf.Max(TickLength, leadSeconds + Mathf.Sqrt(2f * drop / Mathf.Max(0.1f, Rules.FallGravity)) / Mathf.Max(0.01f, speed));
            landing = Terrain.OnGround(landing);
            unit.GlideFrom = unit.Position;
            unit.GlideTo = landing;
            unit.GlideStart = Now;
            unit.GlideEnd = Now + seconds;
            unit.FallLandAt = unit.GlideEnd;
            unit.FallDamage = (Rules.FallDamageBase + Rules.FallDamagePerMeter * drop) * damageMult;
            unit.FallSourceId = source != null ? source.Id : null;
            Emit(EventType.Dash, unit.Id, null, new DashInfo { From = unit.Position, To = landing, Duration = seconds, Forced = true, Fall = true });
            Emit(EventType.Fall, source != null ? source.Id : null, unit.Id, new FallInfo { Height = drop, Duration = seconds, FromJump = fromJump });
            ApplyStun(unit, seconds + Rules.FallLandingSeconds, source, true);
        }

        /// <summary>A falling unit hits the ground: fall damage, credited to whoever knocked it down.</summary>
        private void Land(Unit u)
        {
            u.FallLandAt = -1f;
            if (!u.IsAlive) return;
            FallHurts(u, u.FallDamage, GetUnit(u.FallSourceId));
        }

        /// <summary>'u' hits the ground 'drop' metres down, stunned (one that flies: FlightSystem).</summary>
        internal void HitGround(Unit u, float drop, Unit source)
        {
            FallHurts(u, Rules.FallDamageBase + Rules.FallDamagePerMeter * drop, source);
        }

        private void FallHurts(Unit u, float dealt, Unit source)
        {
            if (dealt <= 0f) return;
            dealt = Executions.Struck(u, source, dealt);
            u.Health -= dealt;
            if (source != null) u.LastAttackerId = source.Id;
            u.LastHitAction = null;
            u.LastHitTag = "fall";
            Emit(EventType.Damage, source != null ? source.Id : null, u.Id, new DamageInfo
            {
                ActionId = "fall", Amount = dealt, Impact = ImpactType.Light, RemainingHealth = u.Health,
            });
        }

        /// <summary>Hit, stunned or shoved mid-jump: the jump fails and the unit falls to the lower of its two sides (out of a Transcended Move's flight, straight down).</summary>
        private void BreakJump(Unit u, Unit source)
        {
            if (TranscendedMoves.Break(u, source)) return;
            if (!u.IsJumping) return;
            Vector3 low = u.JumpFrom.y <= u.JumpTo.y ? u.JumpFrom : u.JumpTo;
            float drop = u.Position.y - low.y;
            u.JumpEnd = -1f;
            u.Move = null;
            ClearChase(u);
            if (u.Phase == UnitPhase.Moving) u.Phase = UnitPhase.Ready;
            else if (u.Phase == UnitPhase.Charging) u.ChargeDecisionAt = Now;
            Emit(EventType.MoveEnded, u.Id, null, new MoveEndedInfo { Position = u.Position });
            StartFall(u, low, drop, 0f, source, true);
        }

        private void StartJump(Unit u, Vector3 from, Vector3 to)
        {
            u.Position = from;
            u.JumpFrom = from;
            u.JumpTo = to;
            u.JumpStart = Now;
            float seconds = TerrainMap.JumpSeconds(to.y - from.y);
            u.JumpEnd = Now + seconds;
            Emit(EventType.Jump, u.Id, null, new JumpInfo { From = from, To = to, Duration = seconds });
        }

        /// <summary>The speed 'u' walks at now: its move speed, slowed by ChargeMoveSpeedMultiplier while it charges.</summary>
        public float WalkSpeedOf(Unit u)
        {
            float speed = u.EffectiveMoveSpeed();
            return u.Phase == UnitPhase.Charging ? Mathf.Max(0.1f, speed * Mathf.Max(0f, Rules.ChargeMoveSpeedMultiplier)) : speed;
        }

        /// <summary>Walking now: on a walk of its own (Moving), or walking while it charges (Charging, with a Move).</summary>
        public static bool IsWalking(Unit u) { return u.Move != null && (u.Phase == UnitPhase.Moving || u.Phase == UnitPhase.Charging); }

        /// <param name="ramp">How its speed builds up (MoveRamp, or a Transcended Move's).</param>
        /// <param name="rampFrom">When it started building up, for a walk that goes on from another (a chase's re-path). Below 0:
        /// a new walk, which goes on from what the unit's last one built up, if it has done nothing since (MomentumOf).</param>
        internal ActiveMove StartMove(Unit unit, List<Vector3> path, WalkRamp ramp, float rampFrom = -1f)
        {
            // A charging unit walks on charging (slowed); its next keep-or-release choice comes when the walk ends.
            if (unit.Phase == UnitPhase.Charging) unit.ChargeDecisionAt = float.MaxValue;
            else unit.Phase = UnitPhase.Moving;
            float moveSpeed = WalkSpeedOf(unit);
            if (rampFrom < 0f) rampFrom = Now - (ramp.Boost > 1f ? 0f : MomentumOf(unit));   // a Transcended Move winds up whatever came before it
            LoseMomentum(unit);   // it is this walk's now, and is remembered again as it ends
            unit.Move = new ActiveMove { Path = path, NextIndex = 1, Speed = moveSpeed, Flying = unit.IsFlyer, Ramp = ramp, RampFrom = rampFrom };
            Emit(EventType.MoveStarted, unit.Id, null, WalkInfo(unit, new List<Vector3>(path)));
            return unit.Move;
        }

        /// <summary>How an ordinary walk's speed builds up (BattleRules.MoveRampStartShare, MoveRampSeconds).</summary>
        public WalkRamp MoveRamp { get { return new WalkRamp { StartShare = Rules.MoveRampStartShare, Seconds = Rules.MoveRampSeconds }; } }

        /// <summary>The views' account of 'u''s walk from here along 'path': its speed now and how far into the ramp it is.</summary>
        internal MoveInfo WalkInfo(Unit u, List<Vector3> path)
        {
            return new MoveInfo { Path = path, Speed = u.Move.Speed, Fly = u.Move.Flying, Ramp = u.Move.Ramp, RampElapsed = RampElapsed(u.Move) };
        }

        private float RampElapsed(ActiveMove move) { return Mathf.Max(0f, Now - move.RampFrom); }

        /// <summary>Metres 'u' walks (or flies) along its way this tick: its speed, built up from the walk's start (WalkRamp).</summary>
        internal float WalkStepLength(Unit u)
        {
            float into = Now - u.Move.RampFrom;
            return u.Move.Ramp.Covered(u.Move.Speed, Mathf.Max(0f, into - TickLength), Mathf.Max(0f, into));
        }

        /// <summary>'u''s walk is ending: what its speed built up stays with it for the next one (KeepMomentum). A Transcended
        /// Move that wound up leaves it at full speed; one cut short in its windup, as a walk just set off on.</summary>
        private void RememberWalk(Unit u)
        {
            if (u.Move == null) return;
            float built = RampElapsed(u.Move);
            if (u.Move.Ramp.Boost > 1f) built = built >= u.Move.Ramp.Seconds ? MoveRamp.Seconds : 0f;
            KeepMomentum(u, built);
        }

        /// <summary>'u' has stopped moving with its speed built up for 'built' seconds: a walk it is ordered on next goes on from there.</summary>
        internal void KeepMomentum(Unit u, float built)
        {
            (u.GetState<WalkMomentumState>() ?? u.AddState(new WalkMomentumState())).Built = Mathf.Min(built, MoveRamp.Seconds);
        }

        /// <summary>'u' did something other than move, or was stunned: its next walk builds up its speed from the start.</summary>
        internal void LoseMomentum(Unit u) { u.RemoveState<WalkMomentumState>(); }

        /// <summary>How far into its build-up (seconds) a walk 'u' sets off on now starts.</summary>
        internal float MomentumOf(Unit u)
        {
            var m = u.GetState<WalkMomentumState>();
            return m != null ? m.Built : 0f;
        }

        /// <summary>Seconds 'u''s walk takes to cover 'length' more metres from now.</summary>
        internal float WalkSecondsLeft(Unit u, float length)
        {
            return u.Move.Ramp.SecondsToCover(u.Move.Speed, Now - u.Move.RampFrom, length);
        }

        /// <summary>windupLeft &gt;= 0 resumes an action a dodge cut short: that much windup, and no costs (already paid).</summary>
        /// <param name="charge">0..1 for a released charge ability (see ReleaseCharge).</param>
        internal void StartAction(Unit unit, UnitCommand cmd, ActionBehavior behavior, float windupLeft = -1f, float charge = 0f)
        {
            bool resuming = windupLeft >= 0f;
            bool recast = !resuming && RecastOpenFor(unit, cmd.Action);   // Incessant: aimed where the first cast was
            if (recast) cmd = AsRecast(unit, cmd);
            var def = cmd.Action;
            bool linkedUse = !resuming && LinkedOpenFor(unit, def);   // a linked ability, right after the one linking to it
            float link = linkedUse ? LinkedScale(unit, def) : 1f;      // winds up and recovers faster
            float speed = unit.EffectiveActionSpeed();
            bool transcend = cmd.Transcend && unit.CanTranscend(def);
            // Rules on a fresh start (AbilityStarting): one may have it cast by a ghost instead, not Transcended (Plight Upon Structure).
            var start = resuming ? null : Hooks.AbilityStarting.Run(this, new AbilityStart { Unit = unit, Def = def, Cmd = cmd, Transcend = transcend });
            if (start != null) transcend = start.Transcend;
            var grant = transcend ? unit.GrantOf(def) : TranscendGrant.None;   // a Transcend an Etching gave it
            if (!resuming) { if (transcend) unit.TranscendedUses.Add(def.Id); else unit.TranscendedUses.Remove(def.Id); }   // its hits carry it, however late
            float etched = WindupScaleFor(unit, def, cmd);   // the rules' scale (a freely aimed one has no target for them to read)
            float windup = resuming ? windupLeft : WindupOf(unit, def) * (transcend && def.CanTranscend ? def.TranscendWindupMultiplier : 1f) * etched
                * (grant == TranscendGrant.QuickWindup ? Mathf.Max(0f, unit.GrantParam(def, "windup_mult", 0.25f)) : 1f)   // Quickness And Lethargy
                * link;
            if (start != null) Hooks.AbilityWindupSet.Run(this, start);   // what the windup spent (Revenge Maxim)
            var carried = !resuming && !behavior.CountsAsMove ? SpendOnAbility(unit, def) : null;   // Clear and Steady, INTENTION (a Dash doesn't spend them)
            unit.Waiting = false;
            LoseMomentum(unit);
            var inst = new ActionInstance
            {
                Actor = unit, Definition = def, Behavior = behavior,
                TargetUnitId = cmd.TargetUnitId, TargetPos = cmd.TargetPos, SecondTargetId = cmd.SecondTargetId,
                StartedAt = Now, ResolveAt = Now + windup, Charge = charge, FreeAimed = cmd.FreeAim,
                Transcended = transcend,
                NoRecovery = grant == TranscendGrant.NoRecovery,
                RecoveryScale = (grant == TranscendGrant.QuickWindup ? Mathf.Max(0f, unit.GrantParam(def, "recovery_mult", 1.25f)) : 1f) * link,
            };
            if (carried != null) inst.Carried = carried;
            inst.FromFlight = unit.TranscendedFlight != null;
            inst.Facing = cmd.Facing;
            inst.LinkedUse = linkedUse;
            inst.LinkDepth = linkedUse ? unit.LinkDepth + 1 : 0;
            unit.Phase = UnitPhase.Windup;
            unit.PhaseEndsAt = inst.ResolveAt;
            unit.ActiveAction = inst;
            if (!behavior.CountsAsMove)   // a Dash is a move: the ability before it can still be followed up
            {
                unit.LastActionId = def.Id;
                unit.LastActionTargetId = cmd.TargetUnitId;
                unit.LastActionPos = cmd.TargetPos;
            }
            if (!resuming)
            {

                inst.UnravelsActor = def.UnravelsOverMaxStrain && unit.Strain + StrainCostOf(unit, def, cmd.TargetUnitId, inst.Transcended) > unit.MaxStrain + 1e-4f;
                PayCosts(unit, def, behavior, cmd.TargetUnitId, inst.Transcended);
                NoteRecastStart(unit, cmd, recast);   // after the costs: they read the open recast
                if (!behavior.CountsAsMove) BreakLinks(unit);   // after the costs (they read the run): any ability but a dash ends a linked run, and opens its own as it lands
                if (!behavior.CountsAsMove) BreakFollowups(unit, def);   // and loses every follow-up but its own
                if (unit.Hover != null && !unit.Hover.OutlastsActions) unit.Hover.EndsAfterAction = true;   // one ability from the air, then it comes down
                if (unit.TemporaryFlight != null && !behavior.CountsAsMove) unit.TemporaryFlight.EndsAfterAction = true;
            }
            var mesmer = unit.Mesmer;
            if (mesmer != null && mesmer.Strike != null && def == mesmer.Strike && mesmer.StrikesLeft > 0) mesmer.StrikesLeft--;

            // Body On Strings: a Transcend that makes the windup Unstoppable.
            if (!resuming && grant == TranscendGrant.UnstoppableWindup)
                ApplyStatus(unit, new StatusEffect { Id = StatusIds.Unstoppable, SourceId = unit.Id, Origin = def, ExpiresAt = inst.ResolveAt + TickLength, Flags = StatusFlags.Unstoppable }, unit);
            // Guarded Approach: a Transcend that shields the user for a while from the cast.
            if (!resuming && grant == TranscendGrant.ShieldOnCast)
                ApplyStatus(unit, new StatusEffect { Id = StatusIds.Shielded, SourceId = unit.Id, ExpiresAt = Now + Mathf.Max(TickLength, unit.GrantParam(def, "seconds", 1.5f)), Shield = Mathf.Max(0f, unit.GrantParam(def, "shield", 40f)) }, unit);
            // Flow State: a Transcend that gives Dodge for a while from the cast.
            if (!resuming && grant == TranscendGrant.DodgeOnCast)
                ApplyStatus(unit, new StatusEffect
                {
                    Id = StatusIds.Evasive, SourceId = unit.Id, Origin = EtchingTraits.FlowState, ExpiresAt = Now + Mathf.Max(TickLength, unit.GrantParam(def, "seconds", 2f)),
                    Modifiers = new List<Modifier> { Modifier.Add(StatId.Dodge, unit.GrantParam(def, "dodge", 0.75f)) },
                }, unit);
            inst.MadeHeavy = !behavior.CountsAsMove && unit.HasFlag(StatusFlags.HeavyAbilities) && ImpactOf(unit, def) == ImpactType.Heavy;   // before the status is spent (AbilityStarted)
            behavior.OnWindupStart(this, inst);
            StepIntoMelee(inst);
            if (!resuming) Weakpoints.OpenOwn(inst);
            Emit(EventType.ActionStarted, unit.Id, cmd.TargetUnitId,
                new ActionStartedInfo { ActionId = def.Id, Windup = windup, Recovery = inst.NoRecovery ? 0f : inst.Stat(ActionStat.Recovery) * inst.RecoveryScale / speed, TargetPos = inst.TargetPos, Transcended = inst.Transcended,
                    Range = unit.RangeOf(def) * behavior.ChargeRangeScale(def, charge), Radius = unit.ActionStat(def, ActionStat.AreaRadius), Heavy = inst.MadeHeavy });   // inst.TargetPos: where OnWindupStart aimed it (the smite's circle); a released charge's reach as charged
            ApplyWindupStatuses(inst);
            Triggers.Fire(new TriggerContext { Type = TriggerType.ActionStarted, Sim = this, Subject = unit, Action = def });
            if (!resuming) AlertTarget(unit, cmd.TargetUnitId);   // an AI target may guard or get away
            if (start != null) Hooks.AbilityStarted.Run(this, start);   // a ghost cast (Plight Upon Structure)
        }

        /// <summary>ActionDefinition.TargetStatusesDuringWindup / SelfStatusesDuringWindup: on the target / the actor while the windup
        /// runs (until ClearWindupStatuses).</summary>
        private void ApplyWindupStatuses(ActionInstance a)
        {
            var target = GetUnit(a.TargetUnitId);
            if (target != null && target != a.Actor) ApplyWhileWinding(a, target, a.Definition.TargetStatusesDuringWindup, true);
            ApplyWhileWinding(a, a.Actor, a.Definition.SelfStatusesDuringWindup, false);
        }

        private void ApplyWhileWinding(ActionInstance a, Unit on, List<StatusSpec> specs, bool checkSide)
        {
            if (specs == null) return;
            foreach (var spec in specs)
            {
                if (checkSide && !spec.AppliesToUnit(a.Actor, on)) continue;
                var s = spec.Create(Now, a.Actor.Id);
                s.ExpiresAt = float.MaxValue;   // taken off when the windup ends, however long it runs
                ApplyStatus(on, s, a.Actor);
            }
        }

        /// <summary>The windup ended (landed, interrupted, or the actor died): take its TargetStatusesDuringWindup back off.</summary>
        private void ClearWindupStatuses(ActionInstance a)
        {
            if (a == null) return;
            RemoveWhileWinding(a, GetUnit(a.TargetUnitId), a.Definition.TargetStatusesDuringWindup);
            RemoveWhileWinding(a, a.Actor, a.Definition.SelfStatusesDuringWindup);
        }

        private void RemoveWhileWinding(ActionInstance a, Unit on, List<StatusSpec> specs)
        {
            if (specs == null || on == null) return;
            foreach (var spec in specs)
            {
                var s = on.GetStatus(spec.Id, spec);
                if (s != null && s.SourceId == a.Actor.Id && s.ExpiresAt >= UntimedStatus) RemoveStatus(on, s);
            }
        }

        /// <summary>
        /// An attack started winding up on an AI-controlled (enemy team) unit: if it is only waiting, or walking with a
        /// Block or Dash it can afford, hand it back for orders now so the AI can guard or get away (see BasicEnemyAI).
        /// </summary>
        private void AlertTarget(Unit attacker, string targetId)
        {
            if (!Rules.AlertAiTargets) return;
            var t = GetUnit(targetId);
            if (t == null || !t.IsAlive || t.Team == attacker.Team || t.Team == Team.Player) return;
            if (t.Phase == UnitPhase.Recovery && t.Waiting) { EndRecoveryNow(t); return; }
            if (t.Phase != UnitPhase.Moving || t.IsJumping || t.Chase != null || IsGliding(t)) return;
            string reason;
            foreach (var def in t.Actions)
                if ((def.BehaviorId == "block" || def.BehaviorId == "dash") && CanAfford(t, def, out reason)) { EndMove(t); return; }
        }

        /// <summary>Cooldown, strain, a consumed required status and on-windup self statuses: what starting it costs.</summary>
        private void PayCosts(Unit unit, ActionDefinition def, ActionBehavior behavior, string targetId, bool transcended = false)
        {
            float strainCost = StrainCostOf(unit, def, targetId, transcended);
            float cooldown = (transcended && def.TranscendCooldown >= 0f ? def.TranscendCooldown : unit.ActionStat(def, ActionStat.Cooldown))   // a Transcend's own cooldown (Unsigned Rebuttal)
                             * Hooks.CooldownScale.Run(this, new CooldownScaling { Unit = unit, Def = def, Target = GetUnit(targetId) }).Scale;   // the rules' (Conscience Flows Into A Shell)
            bool echo = transcended && unit.GrantOf(def) == TranscendGrant.NoCooldown;   // Echo: a Transcend with no cooldown
            if (cooldown > 0f && !echo && !RecastOpenFor(unit, def)) unit.CooldownReadyAt[def.Id] = Now + cooldown;   // a recast leaves the first cast's running
            Hooks.StrainSpending.Run(this, new StrainSpend { Unit = unit, Def = def, Cost = strainCost });   // before the strain lands (Suffer Beyond: does it go past max?)
            AddStrain(unit, strainCost);
            if (strainCost > 0f) Triggers.Fire(new TriggerContext { Type = TriggerType.StrainSpent, Sim = this, Subject = unit, Action = def, Amount = strainCost });
            if (def.HealthCost > 0f)
            {
                float paid = unit.ActionStat(def, ActionStat.HealthCost);
                unit.Health -= paid;   // CanAfford keeps it above 0
                Emit(EventType.Damage, unit.Id, unit.Id, new DamageInfo { ActionId = def.Id, Amount = paid, Impact = ImpactType.Light, RemainingHealth = unit.Health });
            }
            if (def.ConsumesRequiredStatus && !def.ConsumeOnResolve)
                foreach (var id in def.RequiredStatuses()) RemoveStatus(unit, id);
            if (Hooks.CostsPaid.Count > 0) Hooks.CostsPaid.Run(this, new PaidCosts { Unit = unit, Def = def });   // before the on-windup statuses (Devour's HYSTERIA)
            if (def.SelfStatusesOnWindup) ApplySelfStatuses(unit, def);
        }

        private void ApplySelfStatuses(Unit unit, ActionDefinition def)
        {
            foreach (var spec in def.SelfStatuses) ApplyStatus(unit, SelfStatus(unit, def, spec), unit);
        }

        /// <summary>One of an ability's SelfStatuses for its user, made now (it remembers the ability: StatusEffect.FromAction).</summary>
        private StatusEffect SelfStatus(Unit unit, ActionDefinition def, StatusSpec spec)
        {
            var s = spec.Create(Now, unit.Id, def.LinkedAction, unit.DurationScale(def));
            s.FromAction = def;
            MarkFollowupWindow(unit, s);
            return s;
        }
    }
}
