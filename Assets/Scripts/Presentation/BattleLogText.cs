using System.Collections.Generic;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The battle log's line for a timeline event (BattleHUD draws them). Only three things are worth one: a unit interrupted
    /// (an action or a channel), a unit an ability affected (damage, healing, a stun, an Unravel) and a unit DOWNED. Kept
    /// apart from the HUD, with no GUI in it, so the lines can be checked outside Unity. Lines are rich text: a Heavy impact is red and in capitals, a Light one blue.
    /// A unit the log can't name is written "?", and Unknown hears which case it was (see the case names in Who).
    /// </summary>
    public class BattleLogText
    {
        /// <summary>A unit's display name by id; null if the log doesn't know it.</summary>
        public System.Func<string, string> UnitName;
        /// <summary>An ability by id; null if unknown.</summary>
        public System.Func<string, ActionDefinition> Action;
        /// <summary>A "?" was written: the case it was written for.</summary>
        public System.Action<string> Unknown;

        public const string HeavyColor = "#ff5a45", LightColor = "#7ec8ff";

        public string ActionName(string id)
        {
            var def = id != null && Action != null ? Action(id) : null;
            return def != null && !string.IsNullOrEmpty(def.DisplayName) ? def.DisplayName : id;
        }

        private bool Known(string id) { return id != null && UnitName != null && UnitName(id) != null; }

        /// <summary>The unit's name, or "?" (reported to Unknown as 'situation').</summary>
        private string Who(string id, string situation)
        {
            string name = id != null && UnitName != null ? UnitName(id) : null;
            if (name != null) return name;
            if (Unknown != null) Unknown(situation);
            return "?";
        }

        /// <summary>An impact's line in its colour: Heavy red and in capitals, Light blue.</summary>
        public static string Impact(string line, ImpactType impact)
        {
            return impact == ImpactType.Heavy ? "<color=" + HeavyColor + ">" + line.ToUpperInvariant() + "</color>" : "<color=" + LightColor + ">" + line + "</color>";
        }

        /// <summary>The line for 'evt', or null for none.</summary>
        public string Line(TimelineEvent evt)
        {
            switch (evt.Type)
            {
                case EventType.ActionInterrupted:
                    if (!Known(evt.ActorId) || ((InterruptInfo)evt.Payload).Reason == "execution") return null;
                    return GameText.Format("log.interrupted", "{0}'s action is interrupted ({1})", UnitName(evt.ActorId), ReasonText.Of(((InterruptInfo)evt.Payload).Reason));
                case EventType.Damage:
                {
                    var d = (DamageInfo)evt.Payload;
                    if (d.ActionId == "fall")
                        return Impact(GameText.Format("log.fall_damage", "{0} hits the ground for {1:0}", Who(evt.TargetId, "fall damage on an unknown unit"), d.Amount), d.Impact);
                    if (evt.ActorId == evt.TargetId) return null;   // health it paid for an ability
                    string by = Who(evt.ActorId, d.ActionId == "dev" ? "damage from the dev menu (kill, set health)" : evt.ActorId == null ? "damage with no source (a zone or effect with no owner)" : "damage from a unit the log doesn't know");
                    string on = Who(evt.TargetId, "damage on an unknown unit");
                    // A hit that does no damage by design (Subjugate's grab, Amblivate, Torrent of Strife): it still landed.
                    if (d.Amount < 0.5f && d.BlockedAmount < 0.5f && d.ShieldedAmount < 0.5f) return Impact(GameText.Format("log.catches", "{0} catches {1} with {2}", by, on, ActionName(d.ActionId)), d.Impact);
                    return Impact(GameText.Format("log.hits", "{0} {5} {1} with {2} for {3:0}{4}", by, on, ActionName(d.ActionId), d.Amount,
                        (d.BlockedAmount > 0.5f ? GameText.Format("log.blocked", " ({0:0} blocked)", d.BlockedAmount) : "") + (d.ShieldedAmount > 0.5f ? GameText.Format("log.shielded", " ({0:0} shielded)", d.ShieldedAmount) : ""), d.Critical ? GameText.Get("log.word.critically_hits", "critically hits") : GameText.Get("log.word.hits_word", "hits")), d.Impact);
                }
                case EventType.ChannelEnded:
                {
                    var c = (ChannelInfo)evt.Payload;
                    if (!Known(evt.ActorId) || !c.Broken || c.Reason == "death") return null;
                    return GameText.Format("log.channel_broken", "{0}'s {1} is broken ({2})", UnitName(evt.ActorId), ActionName(c.ActionId), ReasonText.Of(c.Reason));
                }
                case EventType.Stun:
                    return GameText.Format("log.stunned", "{0} is stunned for {1:0.00}s", Who(evt.TargetId, "a stun on an unknown unit"), ((StunInfo)evt.Payload).Duration);
                case EventType.Unravel:
                    return GameText.Format("log.unravels", "{0} UNRAVELS", Who(evt.TargetId, "an Unravel of an unknown unit"));
                case EventType.Heal:
                    if (evt.ActorId == null) return null;   // no unit's doing (the tutorial's reset, the dev menu)
                    return GameText.Format("log.heals", "{0} heals {1} for {2:0}", Who(evt.ActorId, "a heal from a healer the log doesn't know"), Who(evt.TargetId, "a heal on an unknown unit"), (float)evt.Payload);
                case EventType.Death:
                    return GameText.Format("log.down", "{0} is DOWNED", Who(evt.TargetId, "the death of an unknown unit"));
            }
            return null;
        }
    }
}
