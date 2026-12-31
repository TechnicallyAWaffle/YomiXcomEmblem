using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: closing in behind a melee windup, and follow-up windows.</summary>
    public partial class BattleSimulation
    {

        /// <summary>
        /// A melee ability winding up at an enemy (ActionBehavior.ApproachesTarget): its user walks toward the target at its
        /// own move speed, as far as the windup allows, stopping MeleeApproachGap from it. Called as the windup starts and
        /// every tick after, so it follows a target that moves. A rooted, lifted or held user stays where it is, and a dodge
        /// or shove under way isn't overridden.
        /// </summary>
        private void StepIntoMelee(ActionInstance a)
        {
            var u = a.Actor; var def = a.Definition;
            if (a.IsFree || u.ActiveAction != a || !a.Behavior.ApproachesTarget(def) || u.ActionStat(def, ActionStat.Range) > Rules.MeleeApproachMaxRange) return;
            if (a.Swing != null) return;   // it has committed: no following a dodge
            var t = GetUnit(a.TargetUnitId);
            if (t == null || t == u || !t.IsAlive || t.Team == u.Team) return;
            if (u.IsRooted || u.IsHeldAloft || u.IsJumping || u.FallLandAt >= 0f || u.AnyState(s => s.BlocksDodgeDash)) return;
            if (u.GlideEnd >= 0f && Mathf.Abs(u.GlideEnd - a.ApproachGlideEnd) > 1e-4f) return;   // someone else's glide
            float left = a.ResolveAt - Now;
            if (left < TickLength * 0.5f) return;
            Vector3 d = t.Position - u.Position; d.y = 0f;
            float dist = d.magnitude, stop = u.BodyRadius + t.BodyRadius + Rules.MeleeApproachGap;
            if (dist <= stop + 0.05f) return;
            if (u.GlideEnd >= 0f && a.ApproachAim.HasValue)
            {
                Vector3 moved = t.Position - a.ApproachAim.Value; moved.y = 0f;
                if (moved.magnitude < Rules.MeleeApproachRetarget) return;   // still heading the right way
            }
            float speed = Mathf.Max(0.1f, u.EffectiveMoveSpeed());
            float travel = Mathf.Min(dist - stop, speed * left);
            if (travel < 0.05f) return;
            // Straight at it or not at all: with someone in the way it stops short of them, never off to a free spot round the target.
            Vector3 to = StepSpot(u, Paths.ClampDash(u.Position, u.Position + d / dist * travel));
            travel = FlatDistance(u.Position, to);
            if (travel < 0.05f) return;
            a.ApproachAim = t.Position;
            Relocate(u, to, travel / speed, false, null, null, true);
            a.ApproachGlideEnd = u.GlideEnd;
        }

        /// <summary>The farthest point along the straight line from 'u' to 'to' where it can stand (where it is, if none is free).</summary>
        private Vector3 StepSpot(Unit u, Vector3 to)
        {
            Vector3 d = to - u.Position; d.y = 0f;
            float len = d.magnitude;
            for (float left = len; left >= 0.05f; left -= 0.1f)
            {
                Vector3 p = u.Position + d / len * left;
                if (IsSpotFree(u, p)) return p;
            }
            return u.Position;
        }

        /// <summary>
        /// Is 's' on 'u' the window of a follow-up (a status one of its abilities needs and uses up)? Then it gets
        /// StatusFlags.FollowupWindow: walking and dashing don't run it down.
        /// </summary>
        private static void MarkFollowupWindow(Unit u, StatusEffect s)
        {
            if (u == null || s == null) return;
            foreach (var a in u.Actions)
            {
                if (a == null || !a.ConsumesRequiredStatus) continue;
                if (System.Array.IndexOf(a.RequiredStatuses(), s.Id) >= 0) { s.Flags |= StatusFlags.FollowupWindow; return; }
            }
        }
    }
}
