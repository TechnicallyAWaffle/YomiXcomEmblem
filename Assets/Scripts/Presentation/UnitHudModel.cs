using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>The icon on a windup bar: an attack's reach, or nothing.</summary>
    public enum WindupKind { None, Melee, Ranged }

    /// <summary>
    /// What the battle HUD shows, as plain state: a readout per unit (health, strain, statuses, what it is doing, its windup)
    /// and the battle log, kept up from the dispatched timeline events only (never the simulation, which runs ahead of
    /// playback), so it stays in sync during slow motion and replays. BattleHUD draws it.
    /// </summary>
    public class UnitHudModel
    {
        /// <summary>Battle log lines kept.</summary>
        public int LogHistory = 60;

        public class UnitReadout
        {
            public string Id;
            public Unit Source;   // as it joined the battle (a copy: what it is made of, its Etchings and abilities; never how it is doing now)
            public string Name;
            public Team Team;
            public float Health, MaxHealth, Strain, MaxStrain;
            public string StrainName;   // what its strain is called (the Forsaken: Entropy); empty: strain
            public float ExecuteAt;   // the last enemy: the share of its max health the squad executes it at (ExecutionMark; 0: not marked)
            public float Shield;   // what its shields will still soak (ShieldChanged): a blue stretch of the health bar
            public readonly List<string> Statuses = new List<string>();
            public List<string> Passives = new List<string>();   // passive ids (PassiveDisplay: their names and what they do)
            public List<ActionDefinition> AlwaysOn = new List<ActionDefinition>();   // its always-on abilities (a Makina's passives: InnatePassive), shown on hover
            public readonly Dictionary<string, int> Stacks = new Dictionary<string, int>();   // stack counts above 1 (Flowing Death's chain)
            // Timed statuses (Trance, Focus under way, a slow on it...): when each runs out, and how long it ran from (for its bar).
            public readonly Dictionary<string, StatusTimerInfo> Timers = new Dictionary<string, StatusTimerInfo>();
            public readonly List<SchemaDefinition> Schemas = new List<SchemaDefinition>();   // the ones it holds, the next one used first
            public bool Damaged;   // it has lost health in this battle: an enemy's bars stay up from then on
            public bool Dead;
            public bool Makina;   // a Makina (UnitDefinition.Makina): once down, its name and bars go, as a fallen enemy's do
            public string Activity = "";
            // Windup in progress (empty name = none): drawn as a filling bar with the ability name and time left.
            public string WindupName, WindupId;
            public float WindupEnd, WindupFull;
            public bool WindupHeavy;
            public WindupKind WindupAttack;   // what the bar's icon shows: an attack's reach, or nothing
            public bool Charging;   // the bar is a charge building toward full power (WindupEnd = full)
            public bool Channeling; // the bar is a channel running out (WindupEnd = when it ends at most)
            public string Holding, HeldBy;   // Subjugate in progress: whom this unit holds / who holds it (names)
            public bool Suspended;           // lifted into the air (Amblivate) until it falls
            public bool Airborne;            // hovering by its own leap (Skyward Demise) until it comes down
        }

        public readonly Dictionary<string, UnitReadout> Units = new Dictionary<string, UnitReadout>();
        /// <summary>The player's units, in order: the squad as it set out, then whoever joins it and its Makina as they arrive, not other summons (the unit list).</summary>
        public readonly List<UnitReadout> Squad = new List<UnitReadout>();
        public readonly Dictionary<string, ActionDefinition> Defs = new Dictionary<string, ActionDefinition>();
        public readonly Dictionary<string, StatusSpec> StatusSpecs = new Dictionary<string, StatusSpec>();
        /// <summary>The Schemas the battle's abilities give, by id.</summary>
        private readonly Dictionary<string, SchemaDefinition> schemas = new Dictionary<string, SchemaDefinition>();
        private readonly HashSet<string> variedStatuses = new HashSet<string>();   // given by abilities with different numbers (Slowed)
        public readonly List<string> Lines = new List<string>();
        private BattleLogText logText;
        public bool BattleOver;

        /// <summary>Start over from the timeline's opening state (a new battle, or a replay seek).</summary>
        public void Rebuild(BattleTimeline timeline)
        {
            Units.Clear();
            Squad.Clear();
            Defs.Clear();
            schemas.Clear();
            Lines.Clear();
            BattleOver = false;
            LogText();
            if (timeline == null) return;
            foreach (var u in timeline.InitialState.Units)
            {
                var r = Join(u);
                if (u.Team == Team.Player && !u.IsMapObjective) Squad.Add(r);
                foreach (var a in u.KnownActions())
                    Learn(a);
            }
            foreach (var a in timeline.InitialState.ExtraActions) if (a != null && !Defs.ContainsKey(a.Id)) Defs[a.Id] = a;   // BROKEN ASCENSION
            // What each status does, from the abilities that give it (for the details panel).
            StatusSpecs.Clear();
            variedStatuses.Clear();
            foreach (var d in Defs.Values)
            {
                foreach (var list in new[] { d.SelfStatuses, d.TargetStatusesOnHit, d.TargetStatusesDuringWindup, d.SelfStatusesDuringWindup, d.AuraStatuses })
                    if (list != null) foreach (var s in list)
                    {
                        StatusSpec known;
                        if (s == null || string.IsNullOrEmpty(s.Id)) continue;
                        if (!StatusSpecs.TryGetValue(s.Id, out known)) StatusSpecs[s.Id] = s;
                        else if (!s.Modifiers.SequenceEqual(known.Modifiers)) variedStatuses.Add(s.Id);
                    }
            }
        }

        /// <summary>A unit's readout as it joins the battle.</summary>
        private UnitReadout Join(Unit u)
        {
            return Units[u.Id] = new UnitReadout
            {
                Id = u.Id, Source = u, Name = u.DisplayName, Team = u.Team,
                Health = u.Health, MaxHealth = u.MaxHealth, Strain = u.Strain, MaxStrain = u.MaxStrain, StrainName = u.StrainName,
                Passives = u.Passives != null ? new List<string>(u.Passives) : new List<string>(), AlwaysOn = AlwaysOnOf(u),
                Makina = u.IsMakina,
            };
        }

        /// <summary>An ability of the battle's, with what it casts and the Schemas it gives.</summary>
        private void Learn(ActionDefinition a)
        {
            for (var d = a; d != null && !Defs.ContainsKey(d.Id); d = d.LinkedAction)
            {
                Defs[d.Id] = d;
                if (d.Schemas != null) foreach (var s in d.Schemas) if (s != null) schemas[s.Id] = s;
            }
        }

        /// <summary>The log's wording, naming units and abilities from what this HUD knows.</summary>
        private void LogText()
        {
            if (logText != null) return;
            logText = new BattleLogText
            {
                UnitName = id => { var r = Get(id); return r != null ? r.Name : null; },
                Action = id => { ActionDefinition d; return id != null && Defs.TryGetValue(id, out d) ? d : null; },
            };
        }

        /// <summary>An ability's display name for the log (its id if it isn't a known action).</summary>
        public string ActionName(string id)
        {
            ActionDefinition def;
            return id != null && Defs.TryGetValue(id, out def) && !string.IsNullOrEmpty(def.DisplayName) ? def.DisplayName : id;
        }

        public string NameOf(string id)
        {
            UnitReadout r;
            return id != null && Units.TryGetValue(id, out r) ? r.Name : "?";
        }

        public UnitReadout Get(string id)
        {
            UnitReadout r;
            return id != null && Units.TryGetValue(id, out r) ? r : null;
        }

        /// <summary>One dispatched event: the readouts and the log follow it.</summary>
        public void Apply(TimelineEvent evt)
        {
            LogText();
            string line = logText.Line(evt);
            if (line != null) AddLine(line);
            var actor = Get(evt.ActorId);
            var target = Get(evt.TargetId);
            switch (evt.Type)
            {
                case TacticsGame.Core.EventType.ActionStarted:
                {
                    var a = (ActionStartedInfo)evt.Payload;
                    if (actor == null) break;
                    if (!a.Free) { actor.Charging = actor.Channeling = false; actor.WindupName = null; }   // a released charge (or anything new) ends the charge bar
                    if (a.Free && actor.WindupName != null) break;   // a reaction (Retaliate) runs alongside the windup: that one's bar stays up
                    if (a.ActionId == "wait") { actor.Activity = a.Transcended ? GameText.Get("hud.activity.focusing_transcended", "focusing (transcended)") : GameText.Get("hud.activity.focusing", "focusing"); break; }
                    if (a.ActionId == "idle") { actor.Activity = ""; break; }   // an AI pausing (not a Focus)
                    actor.Activity = GameText.Format("hud.activity.windup", "{0} (windup)", ActionName(a.ActionId));
                    ActionDefinition def;
                    if (a.Windup > 0f && Defs.TryGetValue(a.ActionId, out def))
                    {
                        actor.WindupFull = a.Windup;
                        actor.WindupEnd = evt.SimTime + a.Windup;
                        actor.WindupId = a.ActionId;
                        actor.WindupName = def.WindupLabel;   // its WindupName if it has one (Grasp and Impel: Grasp)
                        actor.WindupHeavy = a.Heavy || def.ShowsHeavyWindup;   // made Heavy (DENSITY), its impact, or its WindupDisplay override
                        actor.WindupAttack = KindOf(def);
                    }
                    break;
                }
                case TacticsGame.Core.EventType.ActionResolved:
                {
                    if (actor == null) break;
                    var r = (ActionResolvedInfo)evt.Payload;
                    if (r.Free && actor.WindupId != r.ActionId) break;   // a reaction landed: what it is winding up goes on
                    actor.Activity = GameText.Get("hud.activity.recovering", "recovering");
                    actor.WindupName = actor.WindupId = null;
                    break;
                }
                case TacticsGame.Core.EventType.ActionInterrupted:
                    if (actor == null) break;
                    actor.Activity = "";
                    actor.Charging = false;
                    actor.WindupName = null;
                    actor.WindupId = null;
                    break;
                case TacticsGame.Core.EventType.MoveStarted:
                    if (actor != null) actor.Activity = GameText.Get("hud.activity.moving", "moving");
                    break;
                case TacticsGame.Core.EventType.UnitReady:
                    if (actor != null) actor.Activity = "";
                    break;
                case TacticsGame.Core.EventType.Damage:
                {
                    var d = (DamageInfo)evt.Payload;
                    if (target != null) { target.Damaged |= d.RemainingHealth < target.Health; target.Health = d.RemainingHealth; }
                    break;
                }
                case TacticsGame.Core.EventType.Carry:
                {
                    var c = (CarryInfo)evt.Payload;
                    if (actor != null) actor.Holding = c.Carrying ? NameOf(evt.TargetId) : null;
                    if (target != null) target.HeldBy = c.Carrying ? NameOf(evt.ActorId) : null;
                    break;
                }
                case TacticsGame.Core.EventType.ChannelStarted:
                {
                    var c = (ChannelInfo)evt.Payload;
                    if (actor == null) break;
                    actor.Activity = GameText.Get("hud.activity.channeling", "channeling");
                    actor.WindupName = ActionName(c.ActionId);
                    actor.WindupId = c.ActionId;
                    actor.WindupFull = Mathf.Max(0.01f, c.Seconds);
                    actor.WindupEnd = evt.SimTime + c.Seconds;
                    ActionDefinition def;
                    actor.WindupHeavy = Defs.TryGetValue(c.ActionId ?? "", out def) && (def.ShowsHeavyChannel || (c.Heavy && def.ChannelEndsInHit));   // a heavy hit at its end
                    actor.WindupAttack = actor.WindupHeavy ? KindOf(def) : WindupKind.None;
                    actor.Channeling = true;
                    break;
                }
                case TacticsGame.Core.EventType.ChannelEnded:
                {
                    var c = (ChannelInfo)evt.Payload;
                    if (actor == null) break;
                    actor.Channeling = false;
                    actor.WindupName = actor.WindupId = null;
                    actor.Activity = c.Broken ? "" : GameText.Get("hud.activity.recovering", "recovering");
                    break;
                }
                case TacticsGame.Core.EventType.AerialSlam:
                    if (actor != null) actor.Holding = NameOf(evt.TargetId);
                    if (target != null) target.HeldBy = NameOf(evt.ActorId);
                    break;
                case TacticsGame.Core.EventType.AerialSlamEnded:
                    if (actor != null) actor.Holding = null;
                    if (target != null) target.HeldBy = null;
                    break;
                case TacticsGame.Core.EventType.TranscendedFlight:
                    if (actor != null) actor.Activity = GameText.Get("hud.activity.flying", "flying");
                    break;
                case TacticsGame.Core.EventType.Landed:
                    if (actor != null && actor.WindupName == null) actor.Activity = "";
                    break;
                case TacticsGame.Core.EventType.DropStarted:
                    if (target != null) target.Activity = GameText.Get("hud.activity.dropping_in", "dropping in");
                    break;
                case TacticsGame.Core.EventType.Lift:
                {
                    bool hover = ((LiftInfo)evt.Payload).Hover;
                    if (target != null) { if (hover) target.Airborne = true; else target.Suspended = true; }
                    break;
                }
                case TacticsGame.Core.EventType.Dash:
                {
                    var dash = (DashInfo)evt.Payload;
                    if (actor != null && dash.Fall) actor.Airborne = false;   // coming down from a hover (or knocked out of it)
                    if (actor == null || !dash.Teleport) break;
                    actor.Suspended = actor.Airborne = false;   // teleported out of the air: it lands on its feet
                    break;
                }
                case TacticsGame.Core.EventType.Fall:
                {
                    if (target != null) { target.Activity = GameText.Get("hud.activity.falling", "falling"); target.Suspended = false; }
                    break;
                }
                case TacticsGame.Core.EventType.Stun:
                    if (target != null) target.Activity = GameText.Get("hud.activity.stunned", "stunned");
                    break;
                case TacticsGame.Core.EventType.ExecutionMark:
                    if (target != null) target.ExecuteAt = (float)evt.Payload;
                    break;
                case TacticsGame.Core.EventType.ExecutionHold:
                    if (target != null) target.Activity = (bool)evt.Payload ? GameText.Get("hud.activity.stunned", "stunned") : "";
                    break;
                case TacticsGame.Core.EventType.StrainChanged:
                    if (actor != null) actor.Strain = ((StrainInfo)evt.Payload).Total;
                    break;
                case TacticsGame.Core.EventType.TeamChanged:
                    if (actor != null && evt.Payload is Team) actor.Team = (Team)evt.Payload;   // INSANITY: on no side for now
                    break;
                case TacticsGame.Core.EventType.MaximaChanged:
                    if (actor != null) { var m = (MaximaInfo)evt.Payload; actor.MaxHealth = m.MaxHealth; actor.MaxStrain = m.MaxStrain; }   // BROKEN ASCENSION
                    break;
                case TacticsGame.Core.EventType.ShieldChanged:
                    if (actor != null) actor.Shield = (float)evt.Payload;
                    break;
                case TacticsGame.Core.EventType.Heal:
                    if (target != null) target.Health = Mathf.Min(target.MaxHealth, target.Health + (float)evt.Payload);
                    break;
                case TacticsGame.Core.EventType.StatusApplied:
                {
                    var id = (string)evt.Payload;
                    if (target != null && !target.Statuses.Contains(id)) target.Statuses.Add(id);
                    break;
                }
                case TacticsGame.Core.EventType.StatusExpired:
                    if (actor != null) { actor.Statuses.Remove((string)evt.Payload); actor.Timers.Remove((string)evt.Payload); actor.Stacks.Remove((string)evt.Payload); }
                    break;
                case TacticsGame.Core.EventType.SchemasChanged:
                    if (actor == null) break;
                    actor.Schemas.Clear();
                    foreach (var id in (string[])evt.Payload) { SchemaDefinition s; if (schemas.TryGetValue(id, out s)) actor.Schemas.Add(s); }
                    break;
                case TacticsGame.Core.EventType.StatusStacks:
                {
                    var st = (StatusStacksInfo)evt.Payload;
                    if (actor != null) actor.Stacks[st.Id] = st.Stacks;
                    break;
                }
                case TacticsGame.Core.EventType.StatusTimer:
                {
                    var t = (StatusTimerInfo)evt.Payload;
                    if (target == null) break;
                    if (t.ExpiresAt >= BattleSimulation.UntimedStatus) target.Timers.Remove(t.Id);   // until removed: nothing to count down
                    else target.Timers[t.Id] = t;
                    break;
                }
                case TacticsGame.Core.EventType.SpeedChanged:
                {
                    // A windup or charge sped up or slowed down: the bar carries on from where it is, toward the new end.
                    var s = (SpeedInfo)evt.Payload;
                    float end = s.ChargeFullAt >= 0f ? s.ChargeFullAt : s.WindupEndsAt;
                    if (actor == null || end < 0f || actor.WindupId == null || actor.Channeling || (s.ChargeFullAt >= 0f) != actor.Charging) break;
                    float now = evt.SimTime, full = Mathf.Max(0.01f, actor.WindupFull);
                    float left = Mathf.Clamp01((actor.WindupEnd - now) / full);   // the share of the bar still to go
                    actor.WindupFull = left > 1e-3f ? Mathf.Max(0.01f, (end - now) / left) : full;
                    actor.WindupEnd = end;
                    break;
                }
                case TacticsGame.Core.EventType.ChargeStarted:
                {
                    var c = (ChargeInfo)evt.Payload;
                    ActionDefinition cd;
                    if (actor == null) break;
                    actor.Activity = GameText.Get("hud.activity.charging", "charging");
                    actor.WindupName = Defs.TryGetValue(c.ActionId, out cd) ? cd.DisplayName : c.ActionId;
                    actor.WindupId = c.ActionId;
                    actor.WindupFull = Mathf.Max(0.01f, c.MaxSeconds);
                    actor.WindupEnd = evt.SimTime + c.MaxSeconds;
                    actor.WindupHeavy = false;
                    actor.WindupAttack = cd != null ? KindOf(cd) : WindupKind.None;
                    actor.Charging = true;
                    break;
                }
                case TacticsGame.Core.EventType.UnitSpawned:
                {
                    // A unit joins mid-battle: its bars, and its abilities for the details panel. One that nobody summoned joins the squad.
                    var s = (SpawnInfo)evt.Payload;
                    var u = s.Unit;
                    if (u == null) break;
                    Squad.RemoveAll(x => x.Id == u.Id);
                    var joined = Join(u);
                    if (u.Team == Team.Player && !u.IsMapObjective && (u.IsMakina || evt.ActorId == null)) Squad.Add(joined);
                    foreach (var a in u.KnownActions())
                        Learn(a);
                    break;
                }
                case TacticsGame.Core.EventType.Death:
                    if (target != null) { target.Dead = true; target.Health = 0f; target.Timers.Clear(); target.Stacks.Clear(); target.Activity = ""; target.WindupName = null; target.Holding = target.HeldBy = null; target.Suspended = target.Airborne = false; }
                    break;
                case TacticsGame.Core.EventType.BattleEnd:
                    BattleOver = true;
                    break;
            }
        }

        /// <summary>
        /// The line under a unit's name: held or holding (and hanging in the air) says more than the moment-to-moment
        /// activity, which shows otherwise. Empty: nothing to say.
        /// </summary>
        public static string ShownActivity(UnitReadout r)
        {
            string recovering = GameText.Get("hud.activity.recovering", "recovering"), moving = GameText.Get("hud.activity.moving", "moving");
            bool idle = r.Activity == "" || r.Activity == recovering;
            if (r.HeldBy != null) return GameText.Format("hud.activity.held_by", "held by {0}", r.HeldBy);
            if (r.Suspended) return GameText.Get("hud.activity.suspended", "suspended");
            if (r.Airborne && (idle || r.Activity == moving)) return GameText.Get("hud.activity.airborne", "airborne");
            if (r.Holding != null && idle) return GameText.Format("hud.activity.holding", "holding {0}", r.Holding);
            return r.Activity ?? "";
        }

        /// <summary>A status effect as the battle shows it (StatusBar).</summary>
        public struct ShownStatus
        {
            public string Id, Name;
            public Color Color;
            public int Stacks;    // 1: nothing to count
            public bool Timed;    // it runs out, 'Left' seconds from now
            public float Left;
            public float Fill;    // how full its bar is: its time left (or gone, for a countdown to something); full while untimed
        }

        /// <summary>'r''s status effects as of 'clock' (the playback clock), in the order they landed, put into 'into'. Every
        /// display of them (over the units, the unit list, the hover details) shows these.</summary>
        public static void StatusesOf(UnitReadout r, float clock, List<ShownStatus> into)
        {
            into.Clear();
            if (r.Dead) return;
            foreach (var id in r.Statuses)
            {
                if (StatusDisplay.IsHidden(id)) continue;
                var look = StatusDisplay.Get(id);
                StatusTimerInfo t;
                bool timed = r.Timers.TryGetValue(id, out t);
                float left = timed ? Mathf.Max(0f, t.ExpiresAt - clock) : 0f;
                float share = timed && t.Duration > 0f ? Mathf.Clamp01(left / t.Duration) : 1f;
                into.Add(new ShownStatus
                {
                    Id = id, Name = StatusDisplay.NameOf(id).ToUpperInvariant(), Color = look.Color, Stacks = StacksOf(r, id),
                    Timed = timed, Left = left, Fill = timed && look.CountsUp ? 1f - share : share,
                });
            }
        }

        private static int StacksOf(UnitReadout r, string id)
        {
            int n;
            return r.Stacks.TryGetValue(id, out n) ? n : 1;
        }

        /// <summary>The share of its max health 'r' Unravels at, for the UNMAKE on it (0: none), marked on its health bars.</summary>
        public float UnravelsAt(UnitReadout r)
        {
            if (r.Dead || !r.Statuses.Contains(StatusIds.Unmake)) return 0f;
            foreach (var d in Defs.Values)
            {
                var unmaker = ActionBehaviors.Get(d.BehaviorId) as UnmakerBehavior;
                if (unmaker != null) return unmaker.UnravelsAt(d, StacksOf(r, StatusIds.Unmake));
            }
            return 0f;
        }

        public void AddLine(string line)
        {
            Lines.Add(line);
            if (Lines.Count > Mathf.Max(1, LogHistory)) Lines.RemoveAt(0);
        }

        /// <summary>A unit's always-on abilities (ActionDefinition.InnatePassive), for its hover panel.</summary>
        public static List<ActionDefinition> AlwaysOnOf(Unit u)
        {
            var list = new List<ActionDefinition>();
            if (u != null && u.Actions != null) foreach (var a in u.Actions) if (a != null && a.InnatePassive) list.Add(a);
            return list;
        }

        /// <summary>What a status does, from the ability data that gives it ("Dodge +30%, stun immune"), or null if unknown.</summary>
        public string StatusEffects(string id)
        {
            StatusSpec s;
            if (!StatusSpecs.TryGetValue(id, out s)) return null;
            if (variedStatuses.Contains(id)) return StatusRichText.Format(StatusGlossary.Describe(id));   // no one ability's numbers are right for it
            var parts = new List<string>();
            if (s.Modifiers != null) foreach (var m in s.Modifiers) parts.Add(StatText.Name(m.Stat) + " " + StatText.Change(m));
            if (s.ActionModifiers != null) foreach (var m in s.ActionModifiers) parts.Add(StatText.Label(m, ActionName) + " " + StatText.Change(m));
            var cells = new List<KeyValuePair<string, string>>();
            var notes = new List<string>();
            StatText.Describe(s.Flags, cells, notes);
            foreach (var c in cells) parts.Add(c.Key + " " + c.Value);
            parts.AddRange(notes);
            if (s.ForbidsActions != null && s.ForbidsActions.Count > 0) parts.Add(GameText.Format("hud.status.forbids", "can't use {0}", string.Join(", ", s.ForbidsActions.ConvertAll(ActionName).ToArray())));
            return parts.Count > 0 ? string.Join("; ", parts.ToArray()) : null;
        }

        /// <summary>The icon for an ability's windup bar: melee or ranged for anything that hits enemies, none otherwise.</summary>
        public static WindupKind KindOf(ActionDefinition def)
        {
            if (!def.IsAttack) return WindupKind.None;
            return def.IsRanged ? WindupKind.Ranged : WindupKind.Melee;
        }
    }
}
