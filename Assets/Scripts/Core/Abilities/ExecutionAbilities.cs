using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// An execution ability (ExecutionSystem): one unit's part in finishing off the last enemy. Never ordered: Perform plays it, step
    /// by step, each 'yield return' the seconds until the next. It always lands; its hits (ExecutionTurn.Strike) split the part's share of
    /// the enemy's health evenly, and a finisher's Kill ends it. Its numbers are parameters of the ability; 'delay' is how long after it
    /// the next part starts. Perform is also run dry, ahead of time, to know how it goes: it must act only through the turn.
    /// </summary>
    public class ExecutionBehavior : ActionBehavior
    {
        internal static readonly ExecutionBehavior Plain = new ExecutionBehavior();

        /// <summary>Is 'def' an execution ability?</summary>
        public static bool Is(ActionDefinition def) { return def != null && ActionBehaviors.Get(def.BehaviorId) is ExecutionBehavior; }

        protected static readonly BehaviorParam Delay = new BehaviorParam("delay", 0.2f);
        protected static BehaviorParam Number(string key, float value) { return new BehaviorParam(key, value); }

        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; } }
        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects) { }

        /// <summary>Where the user stands to start (ExecutionTurn.TakePlace). Asked as the execution is set off, for the enemy where the parts
        /// before leave it, and the user gets there right on its turn. Work it out from the turn's EnemyAt, ActorAt and what builds on them.</summary>
        public virtual Vector3 Place(ExecutionTurn t) { return t.Beside(); }

        /// <summary>One blow from beside it: what an ability with a behavior that isn't an execution's does.</summary>
        public virtual IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return t.TakePlace();
            yield return t.Pose(t.Sped(0.4f));
            t.Strike(ImpactType.Heavy);
        }
    }

    // ---------------------------------------------------------------------- starters

    /// <summary>Teleports behind the enemy and uppercuts it into the air (Fighter).</summary>
    public class ExecutionUppercutBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("seconds", 0.75f); yield return Number("rise_seconds", 0.4f); yield return Number("height", 4f); } }


        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            t.Teleport(t.Actor, t.Airborne ? t.BehindAloft() : t.Behind());
            yield return t.Pose(t.P("seconds") - t.P("rise_seconds"));
            t.Strike(ImpactType.Heavy);
            yield return t.Launch(t.P("height"), t.P("rise_seconds"));
            if (t.Aloft) t.Drop(t.Actor, t.Sped(0.35f));
        }
    }

    /// <summary>Winds up and fires one powerful shot (Sharpshooter).</summary>
    public class ExecutionPowerShotBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("seconds", 0.75f); yield return Number("distance", 9f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Sees(t.ActorAt) ? t.ActorAt : t.Spot(-t.Toward, t.P("distance"), true); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return t.TakePlace();   // the enemy got behind something since
            yield return t.Pose(t.P("seconds"));
            t.Strike(ImpactType.Heavy);
        }
    }

    /// <summary>Lifts the enemy into the air from where it stands (Paradigm Caster).</summary>
    public class ExecutionLiftBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("seconds", 0.5f); yield return Number("height", 3.5f); } }


        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            t.Pose(t.P("seconds"));
            yield return t.Launch(t.P("height"), t.P("seconds"));
            t.Strike();
        }
    }

    /// <summary>Leaps in an arc to the enemy and slams down on it (Tank).</summary>
    public class ExecutionLeapSlamBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("seconds", 0.75f); yield return Number("height", 4.5f); } }


        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            Vector3 to = t.Beside();
            t.Pose(t.P("seconds"));
            yield return t.Dash(t.Actor, to, t.P("seconds"), t.P("height"));
            t.Strike(ImpactType.Heavy);
            if (t.Airborne) yield return t.Drop(t.Enemy, t.Sped(0.2f));   // slammed down with it
        }
    }

    /// <summary>Goes up to the enemy and strikes it 'count' times, evenly over 'seconds': teleporting (the Duelist's opener) or with
    /// a Transcended Move, behind it or beside it (the Fighter's and the Diverged Forsaken's follow-ups build on it).</summary>
    public class ExecutionSlashesBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("seconds", 0.75f); yield return Number("count", 3f); yield return Number("teleports", 0f); yield return Number("behind", 0f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Airborne ? t.BehindAloft() : t.P("behind") > 0f ? t.Behind() : t.Beside(); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            if (t.P("teleports") > 0f) t.Teleport(t.Actor, Place(t)); else yield return t.TakePlace();
            int count = Mathf.Max(1, Mathf.RoundToInt(t.P("count")));
            for (int i = 0; i < count; i++) { yield return t.Pose(t.P("seconds") / count); t.Strike(); }
            if (t.Aloft) t.Drop(t.Actor, t.Sped(0.35f));
        }
    }

    /// <summary>Teleports near the enemy and has its SummonUnit (the Fractal: a new one, or its own already out) collapse on it at once (Strategist).</summary>
    public class ExecutionFractalBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("seconds", 0.4f); yield return Number("distance", 5f); yield return Number("radius", 5f); } }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            float seconds = t.P("seconds");
            t.Teleport(t.Actor, t.Spot(-t.Toward, t.P("distance"), true));
            Vector3 at = t.Spot(ExecutionTurn.Turned(t.Toward, 90f), 2.5f);
            System.Action<Unit> collapse = m => t.Fx("collapsing_boundary", m.Position + Vector3.up, t.P("radius"), m);
            var own = t.Summoned();
            if (own != null) { t.Teleport(own, at); collapse(own); }
            else t.Summon(at, collapse);
            yield return t.Pose(seconds);
            t.Strike(ImpactType.Heavy, true);
        }
    }

    /// <summary>Dashes up to the enemy and slams the ground, knocking it into the air (Forsaken, Diverged).</summary>
    public class ExecutionGroundSlamBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("seconds", 0.75f); yield return Number("dash_seconds", 0.2f); yield return Number("rise_seconds", 0.3f); yield return Number("height", 4f); } }


        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return t.Dash(t.Actor, t.Beside(), t.P("dash_seconds"));
            yield return t.Pose(Mathf.Max(0f, t.P("seconds") - t.P("dash_seconds") - t.P("rise_seconds")));
            t.Strike(ImpactType.Heavy);
            t.Fx("exec_crash", t.ActorAt, 3f);
            yield return t.Launch(t.P("height"), t.P("rise_seconds"));
        }
    }

    // ---------------------------------------------------------------------- followups

    /// <summary>A flurry from behind; on an enemy in the air, one blow that sends it into the ground instead (Fighter).</summary>
    public class ExecutionFlurryBehavior : ExecutionSlashesBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { foreach (var p in base.Parameters) yield return p; yield return Number("spike_seconds", 1f); yield return Number("fall_seconds", 0.25f); } }


        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            if (!t.Airborne) { var flurry = base.Perform(t); while (flurry.MoveNext()) yield return flurry.Current; yield break; }
            yield return t.TakePlace();
            yield return t.Pose(t.P("spike_seconds") - t.P("fall_seconds"));
            t.Strike(ImpactType.Heavy);
            yield return t.Drop(t.Enemy, t.P("fall_seconds"));
            t.Fx("exec_crash", t.EnemyAt, 2.5f);
            t.Drop(t.Actor, t.Sped(0.35f));
        }
    }

    /// <summary>Dashes from place to place around the enemy, a shot from each (Sharpshooter).</summary>
    public class ExecutionSkirmishBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("count", 5f); yield return Number("dash_seconds", 0.1f); yield return Number("shot_seconds", 0.2f); yield return Number("distance", 7f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Spot(-t.Toward, t.P("distance"), true); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return t.TakePlace();
            for (int i = 0; i < Mathf.RoundToInt(t.P("count")); i++)
            {
                float turn = (35f + 40f * t.Random01()) * (t.Random01() < 0.5f ? -1f : 1f);
                yield return t.Dash(t.Actor, t.Spot(ExecutionTurn.Turned(-t.Toward, turn), t.P("distance") * (0.8f + 0.4f * t.Random01()), true), t.P("dash_seconds"));
                yield return t.Pose(t.P("shot_seconds"));
                t.Strike();
            }
        }
    }

    /// <summary>'count' projectiles at the enemy over 'seconds', each 'flight_seconds' in the air: homing ones (ProjectileHoming) swing
    /// out wide and curve in, others fly straight (Paradigm Caster; the Forsaken's volley).</summary>
    public class ExecutionBarrageBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("count", 10f); yield return Number("seconds", 0.7f); yield return Number("flight_seconds", 0.45f); yield return Number("distance", 8f); yield return Number("spread", 3f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Spot(-t.Toward, t.P("distance"), true); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return t.TakePlace();
            int count = Mathf.Max(1, Mathf.RoundToInt(t.P("count")));
            float flight = t.P("flight_seconds");
            for (int i = 0; i < count; i++)
            {
                if (i % 2 == 0) t.Pose(t.P("seconds") / count * 2f);
                Vector3 side = Vector3.zero;
                if (t.Def.ProjectileHoming != ProjectileHoming.None)
                    side = (ExecutionTurn.Turned(t.Toward, 90f) * (i % 2 == 0 ? 1f : -1f) * (0.4f + 0.6f * t.Random01()) + Vector3.up * t.Random01()) * t.P("spread");
                t.Shoot(flight, side);
                yield return t.P("seconds") / count;
            }
            yield return flight;   // until the last lands
        }
    }

    /// <summary>Grabs the enemy and tosses it away; one in the air is pulled down first and then struck away (Tank).</summary>
    public class ExecutionTossBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("grab_seconds", 0.5f); yield return Number("toss_seconds", 0.25f); yield return Number("strike_seconds", 0.25f); yield return Number("distance", 7f); } }


        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            bool aloft = t.Airborne;
            yield return t.TakePlace();
            if (aloft)
            {
                t.Pose(t.P("grab_seconds"));
                yield return t.Drop(t.Enemy, t.P("grab_seconds"));
                t.Fx("exec_crash", t.EnemyAt, 2.5f);
                yield return t.Pose(t.P("strike_seconds"));
            }
            else
            {
                t.Strike();   // takes hold
                t.Fly(t.Enemy, LeapArc.Rise(t.EnemyAt, t.EnemyAt + Vector3.up * 0.6f, t.Sped(0.2f)));
                yield return t.Pose(t.P("grab_seconds"));
            }
            t.Strike(ImpactType.Heavy);
            yield return t.Dash(t.Enemy, t.KnockedTo(t.Toward, t.P("distance")), t.P("toss_seconds"), 1.2f);
        }
    }

    /// <summary>Dashes around the enemy, cutting it each time; in the air, through it, from a new angle each time (Duelist).</summary>
    public class ExecutionDashFlurryBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("count", 5f); yield return Number("seconds", 0.75f); yield return Number("distance", 2.5f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Airborne ? t.BehindAloft() : t.Behind(); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            bool aloft = t.Airborne;
            int count = Mathf.Max(1, Mathf.RoundToInt(t.P("count")));
            float each = t.P("seconds") / count, distance = t.P("distance");
            yield return t.TakePlace();
            Vector3 dir = -t.Toward;
            for (int i = 0; i < count; i++)
            {
                Vector3 from = t.ActorAt, to;
                if (aloft)
                {
                    // On through it and out the far side, turned off the line it came in by.
                    dir = ExecutionTurn.Turned(t.Toward, -50f + 100f * t.Random01());
                    to = t.EnemyAt + dir * distance + Vector3.up * ((t.Random01() - 0.5f) * 2.5f);
                    to.y = Mathf.Max(to.y, t.Sim.Terrain.HeightAt(to) + 0.5f);
                    t.After(each * 0.5f, () => t.Strike());
                    yield return t.Fly(t.Actor, new LeapArc { From = from, Control = t.EnemyAt, To = to, Seconds = each });
                }
                else
                {
                    Vector3 half = ExecutionTurn.Turned(dir, 65f);
                    dir = ExecutionTurn.Turned(dir, 130f);
                    to = t.Spot(dir, distance);
                    t.After(each * 0.5f, () => t.Strike());
                    yield return t.Fly(t.Actor, new LeapArc { From = from, Control = TerrainMap.Level(t.EnemyAt + half * (distance * 1.7f), (from.y + to.y) * 0.5f), To = to, Seconds = each });
                }
            }
            if (t.Aloft) t.Drop(t.Actor, t.Sped(0.35f));
        }
    }

    /// <summary>Lets the enemy go: it dashes for its life, and is warped right back. One in the air is warped to the ground (Strategist).</summary>
    public class ExecutionWarpBackBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Delay; yield return Number("seconds", 0.25f); yield return Number("distance", 8f); yield return Number("flight_distance", 7f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Spot(-t.Toward, t.P("distance"), true); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            bool aloft = t.Airborne;
            yield return t.TakePlace();
            t.Pose(t.P("seconds"));
            Vector3 back = t.Under;
            if (aloft) yield return t.P("seconds");
            else
            {
                t.Release();
                yield return t.Dash(t.Enemy, t.KnockedTo(t.Toward, t.P("flight_distance")), t.P("seconds"));
            }
            t.Teleport(t.Enemy, back);
            t.Hold();
            t.Strike(ImpactType.Heavy);
        }
    }

    /// <summary>Attacks it up close; one in the air gets a swarm of homing projectiles instead (Forsaken, Diverged).</summary>
    public class ExecutionMaulBehavior : ExecutionSlashesBehavior
    {
        private static readonly ExecutionBarrageBehavior barrage = new ExecutionBarrageBehavior();
        public override IEnumerable<BehaviorParam> Parameters { get { foreach (var p in base.Parameters) yield return p; yield return Number("swarm_count", 20f); yield return Number("swarm_seconds", 1f); yield return Number("flight_seconds", 0.4f); yield return Number("distance", 7f); yield return Number("spread", 4f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Airborne ? t.Spot(-t.Toward, t.P("distance"), true) : base.Place(t); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            if (!t.Airborne) { var maul = base.Perform(t); while (maul.MoveNext()) yield return maul.Current; yield break; }
            yield return t.TakePlace();
            int count = Mathf.Max(1, Mathf.RoundToInt(t.P("swarm_count")));
            float flight = t.P("flight_seconds"), each = Mathf.Max(0f, t.P("swarm_seconds") - flight) / count;
            t.Pose(t.P("swarm_seconds"));
            for (int i = 0; i < count; i++)
            {
                t.Shoot(flight, (ExecutionTurn.Turned(t.Toward, 90f) * (t.Random01() * 2f - 1f) + Vector3.up * (0.2f + t.Random01())) * t.P("spread"));
                yield return each;
            }
            yield return flight;
        }
    }

    // ---------------------------------------------------------------------- finishers

    /// <summary>One huge blow that knocks the enemy into the nearest wall, or 'distance' away with none in reach (Fighter).</summary>
    public class ExecutionWallStrikeBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Number("seconds", 0.75f); yield return Number("distance", 30f); yield return Number("speed", 60f); } }

        public override Vector3 Place(ExecutionTurn t)
        {
            Vector3 dir, end;
            if (!t.NearestWall(t.P("distance"), out dir, out end)) dir = t.RandomDirection();
            t.Aim = dir;
            return t.Spot(-dir, t.Reach);
        }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return t.TakePlace();
            yield return t.Pose(t.P("seconds"));
            t.Strike(ImpactType.Heavy);
            Vector3 end = t.KnockedTo(t.Aim, t.P("distance"));
            yield return t.Dash(t.Enemy, end, t.Sped(Mathf.Max(0.1f, BattleSimulation.FlatDistance(t.EnemyAt, end) / Mathf.Max(1f, t.P("speed")))));
            t.Fx("exec_crash", end, 3f);
            t.Kill();
        }
    }

    /// <summary>One shot straight down from high above it (Sharpshooter).</summary>
    public class ExecutionSkyShotBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Number("seconds", 1f); yield return Number("height", 9f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Under - t.Toward * 0.5f + Vector3.up * t.P("height"); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return t.TakePlace();
            yield return t.Pose(t.P("seconds"));
            t.Strike(ImpactType.Heavy);
            t.Kill();
        }
    }

    /// <summary>A huge blast centred on the enemy (Paradigm Caster).</summary>
    public class ExecutionCataclysmBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Number("seconds", 1f); yield return Number("radius", 9f); yield return Number("distance", 6f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Spot(-t.Toward, t.P("distance"), true); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return t.TakePlace();
            t.Blast(t.Under, t.P("radius"), t.P("seconds"));
            yield return t.Pose(t.P("seconds"));
            t.Strike(ImpactType.Heavy, true);
            t.Kill();
        }
    }

    /// <summary>Carries the enemy up and slams it down behind itself, along Heretic's Ascent's way (the ability's Aerial slam numbers) (Tank).</summary>
    public class ExecutionAscentBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Number("grab_seconds", 0.2f); } }
        public override ActionSection Sections { get { return base.Sections | new AerialSlamBehavior().Sections; } }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return Mathf.Max(t.TakePlace(), t.Settling());
            yield return t.Pose(t.P("grab_seconds"));
            t.Strike();
            yield return t.Ascend();
            t.Strike(ImpactType.Heavy);
            t.Kill();
        }
    }

    /// <summary>One dash clean through the enemy (Duelist).</summary>
    public class ExecutionPassBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Number("seconds", 0.75f); yield return Number("distance", 3f); yield return Number("dash_seconds", 0.12f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Behind(t.P("distance")); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return t.TakePlace();
            yield return t.Pose(t.P("seconds"));
            yield return t.Dash(t.Actor, t.Behind(t.P("distance")), t.P("dash_seconds"));
            t.Strike(ImpactType.Heavy);
            t.Kill();
        }
    }

    /// <summary>Its SummonUnit (the Monolith: its own already out, or a new one) comes crashing down on the enemy (Strategist).</summary>
    public class ExecutionMonolithBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Number("rise_seconds", 0.45f); yield return Number("crash_seconds", 0.3f); yield return Number("height", 11f); yield return Number("radius", 5f); yield return Number("distance", 6f); } }

        public override Vector3 Place(ExecutionTurn t) { return t.Spot(-t.Toward, t.P("distance"), true); }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return t.TakePlace();
            float rise = t.P("rise_seconds"), crash = t.P("crash_seconds");
            Vector3 under = t.Under, top = under + Vector3.up * t.P("height");
            var monolith = t.Summoned();
            t.Pose(rise + crash);
            if (monolith != null) t.Fly(monolith, LeapArc.Rise(monolith.Position, top, rise));
            else t.Summon(under, m => { monolith = m; t.Teleport(m, top); });
            yield return rise;
            if (monolith != null) yield return t.Fly(monolith, LeapArc.Crash(monolith.Position, under, crash));
            t.Fx("exec_crash", under, t.P("radius"), monolith);
            t.Strike(ImpactType.Heavy, true, monolith);
            t.Kill();
        }
    }

    /// <summary>One powerful blow up close (Forsaken, Diverged).</summary>
    public class ExecutionRendBehavior : ExecutionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return Number("seconds", 0.6f); } }

        public override IEnumerator<float> Perform(ExecutionTurn t)
        {
            yield return Mathf.Max(t.TakePlace(), t.Settling());
            yield return t.Pose(t.P("seconds"));
            t.Strike(ImpactType.Heavy);
            t.Kill();
        }
    }
}
