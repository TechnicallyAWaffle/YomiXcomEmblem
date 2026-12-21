using System.Collections.Generic;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// How each passive (UnitDefinition.Passives) reads on screen: its name and what it does, for the unit details panel
    /// (BattleHUD shows an enemy's passives when it is hovered). A passive missing here still shows, by a name made from
    /// its id and no description.
    /// </summary>
    public static class PassiveDisplay
    {
        /// <summary>Its name and text (GameText lines, "passive...": Tuning &amp; Text); false for one with no entry here.</summary>
        private static bool Find(string id, out string name, out string text)
        {
            switch (id)
            {
                case Passives.StrainReliefOnDodge: name = GameText.Get("passive.strain_relief.name", "Strain Relief"); text = GameText.Get("passive.strain_relief.text", "Dodging an attack sheds strain."); return true;
                case Passives.Ascension: name = GameText.Get("passive.ascension.name", "Ascension"); text = GameText.Get("passive.ascension.text", "Once, below 30% health: it shakes off every stun and casts DESPERATE ASCENSION."); return true;
                case ForsakenRules.EntropyBeast: name = GameText.Get("passive.entropy_beast.name", "Entropy Beast"); text = GameText.Get("passive.entropy_beast.text", "At maximum Entropy it casts NEUROSIS and turns Diverged instead of being UNRAVELED. While Diverged, its Entropy drains and HYSTERIA builds: at maximum HYSTERIA it casts SHATTERED MIND, and when its Entropy runs out it casts REGRESSION and is Composed again."); return true;
                case TerritoryRules.Territorial: name = GameText.Get("passive.territorial.name", "Territorial"); text = GameText.Get("passive.territorial.text", "Guards an objective: it attacks anyone who comes onto the ground around it, which grows as the battle goes on, and never leaves that ground."); return true;
                case Passives.KarranosSigil: name = GameText.Get("passive.karranos_sigil.name", "Karranos Sigil"); text = GameText.Get("passive.karranos_sigil.text", "Breaking an enemy's weakpoint makes it your NEMESIS for 5 seconds (one at a time). You deal 30% more damage to your NEMESIS. When your NEMESIS tries to hit you, it is parried automatically and is no longer your NEMESIS."); return true;
                case DeliverancePassives.UnravelResistance: name = GameText.Get("passive.unravel_resistance.name", "Unravel Resistance"); text = GameText.Get("passive.unravel_resistance.text", "Unravel stuns it for half as long."); return true;
                case DeliverancePassives.FreedomsEmbrace: name = GameText.Get("passive.freedoms_embrace.name", "Freedom's Embrace"); text = GameText.Get("passive.freedoms_embrace.text", "While it lives, orders must be given within 20 seconds. When the time runs out it stuns every other unit on the map, drops the squad's orders and acts at once, Unstoppable."); return true;
                case DeliverancePassives.SplitTheMinds: name = GameText.Get("passive.split_the_minds.name", "Split The Minds"); text = GameText.Get("passive.split_the_minds.text", "The blow that would kill it leaves it at 1 health: it rises into the air, stunning every other unit, and splits into its four parts. Every other enemy on the field loses 75% of its maximum health, and every unit is pushed 9m away."); return true;
                case StrategistPassives.ConscienceFlows: name = GameText.Get("passive.conscience_flows_into_a_shell.name", "Conscience Flows Into A Shell"); text = GameText.Get("passive.conscience_flows_into_a_shell.text", "Targeted abilities used on a Makina go on half their cooldown."); return true;
                case StrategistPassives.SharedForce: name = GameText.Get("passive.shared_force.name", "Shared Force"); text = GameText.Get("passive.shared_force.text", "Any FORCE it gains is also granted to the Makina it summoned, for as long as it lasts."); return true;
                case DeliverancePassives.HuntsTheSquad: name = GameText.Get("passive.hunts_the_squad.name", "Hunts The Squad"); text = GameText.Get("passive.hunts_the_squad.text", "Hidden: counts a squad unit as 25% nearer when it picks whom to fight."); return true;
                case DeliverancePassives.UnboundTime: name = GameText.Get("passive.unbound_time.name", "Unbound Time"); text = GameText.Get("passive.unbound_time.text", "While it lives, time doesn't stop for orders: it creeps on, faster the longer they take."); return true;
                case DeliveranceParts.PathToVictory: name = GameText.Get("passive.path_to_victory.name", "Path To Victory"); text = GameText.Get("passive.path_to_victory.text", "Copied abilities have 75% more range. A stack of SEE BEFORE ITSELF every 5s (up to 3): while it has one it has 100% Dodge, and each dodge spends one."); return true;
                case DeliveranceParts.PlightUponStructure: name = GameText.Get("passive.plight_upon_structure.name", "Plight Upon Structure"); text = GameText.Get("passive.plight_upon_structure.text", "Copied abilities cost 50% less strain and have 50% shorter cooldowns. Transcending one that costs strain summons a ghost that casts it again, at a different target if it can."); return true;
                case DeliveranceParts.SingleMindedPerfection: name = GameText.Get("passive.singleminded_perfection.name", "Singleminded Perfection"); text = GameText.Get("passive.singleminded_perfection.text", "Copied abilities have 30% shorter windup and recovery. At max strain it doesn't Unravel: it casts EQUIPOSE instead."); return true;
                case DeliveranceParts.LastAttachments: name = GameText.Get("passive.last_attachments.name", "Last Attachments"); text = GameText.Get("passive.last_attachments.text", "Block and Transcended Block cost 75% less strain. Allies within 15m have +50% Block."); return true;
            }
            name = text = null;
            return false;
        }

        public static string NameOf(string id)
        {
            string name, text;
            if (Find(id, out name, out text)) return name;
            return string.IsNullOrEmpty(id) ? "" : char.ToUpperInvariant(id[0]) + id.Substring(1).Replace('_', ' ');
        }

        /// <summary>Passives never shown on a unit's panel (Deliverance's leaning toward the squad).</summary>
        private static readonly HashSet<string> Hidden = new HashSet<string> { DeliverancePassives.HuntsTheSquad };

        public static bool IsHidden(string id) { return id != null && Hidden.Contains(id); }

        /// <summary>What the passive does, or null if there's no text for it.</summary>
        public static string DescriptionOf(string id)
        {
            string name, text;
            return Find(id, out name, out text) ? text : null;
        }
    }
}
