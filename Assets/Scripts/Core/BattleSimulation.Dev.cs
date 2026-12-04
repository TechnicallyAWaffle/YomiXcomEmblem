using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Developer cheats (the ~ dev menu). Each one goes through the timeline like a real hit or heal, so the views and HUD
    /// follow; none of them is used by the game itself.
    /// </summary>
    public partial class BattleSimulation
    {

        /// <summary>Kills every living unit on 'team' now, and calls off its reinforcements still to drop in. With no one left on a
        /// side, the battle ends (Outcome is set).</summary>
        public void DevKillTeam(Team team)
        {
            Recording(BattleCall.ForTeam(BattleCallKind.DevKillTeam, team));
            try
            {
            if (Outcome != BattleOutcome.InProgress) return;
            Reinforcements.CancelDrops(d => d.Team == team);   // reinforcements still on their way don't come (so Win Battle wins)
            foreach (var u in State.Units.Where(x => x.Team == team && x.IsAlive).ToList()) DevKill(u);
            ProcessDeaths();
            }
            finally { EndRecording(); }
        }

        /// <summary>Kills one unit now.</summary>
        public void DevKillUnit(Unit u)
        {
            Recording(BattleCall.Unit(BattleCallKind.DevKillUnit, u != null ? u.Id : null));
            try
            {
            if (Outcome != BattleOutcome.InProgress || u == null || !u.IsAlive) return;
            DevKill(u);
            ProcessDeaths();
            }
            finally { EndRecording(); }
        }

        private void DevKill(Unit u)
        {
            Hooks.DevKilling.Run(this, u);   // a dev kill is final: rules that would bring it back stand down (Split The Minds)
            u.Statuses.RemoveAll(s => s.Has(StatusFlags.Unkillable));
            float amount = Mathf.Max(0f, u.Health);
            u.Health = 0f;
            u.LastAttackerId = null;
            u.LastHitAction = null;
            u.LastHitTag = "dev";
            Emit(EventType.Damage, null, u.Id, new DamageInfo { ActionId = "dev", Amount = amount, Impact = ImpactType.Heavy, RemainingHealth = 0f });
        }

        /// <summary>This team's living units back to full health, no strain, and every cooldown ready.</summary>
        public void DevRestoreTeam(Team team)
        {
            Recording(BattleCall.ForTeam(BattleCallKind.DevRestoreTeam, team));
            try
            {
            if (Outcome != BattleOutcome.InProgress) return;
            foreach (var u in State.Units)
            {
                if (u.Team != team || !u.IsAlive) continue;
                float heal = u.MaxHealth - u.Health;
                u.Health = u.MaxHealth;
                if (heal > 0f) Emit(EventType.Heal, null, u.Id, heal);
                float strain = u.Strain;
                u.Strain = 0f;
                if (strain > 0f) Emit(EventType.StrainChanged, u.Id, null, new StrainInfo { Amount = -strain, Total = 0f });
                u.CooldownReadyAt.Clear();
            }
            }
            finally { EndRecording(); }
        }

        /// <summary>This team's living units down to 1 health (for testing kills and low-health behavior).</summary>
        public void DevWeakenTeam(Team team)
        {
            Recording(BattleCall.ForTeam(BattleCallKind.DevWeakenTeam, team));
            try
            {
            if (Outcome != BattleOutcome.InProgress) return;
            foreach (var u in State.Units)
            {
                if (u.Team != team || !u.IsAlive || u.Health <= 1f) continue;
                float amount = u.Health - 1f;
                u.Health = 1f;
                Emit(EventType.Damage, null, u.Id, new DamageInfo { ActionId = "dev", Amount = amount, Impact = ImpactType.Light, RemainingHealth = 1f });
            }
            }
            finally { EndRecording(); }
        }

        /// <summary>DealDamage's dev overrides: god mode for the player's units, one-hit kills from them.</summary>
        private void DevAdjustDamage(Unit src, Unit target, ref float dealt)
        {
            if (DevInvulnerablePlayers && target.Team == Team.Player) dealt = 0f;
            else if (DevOneHitKills && src != null && src.Team == Team.Player && target.Team != Team.Player && dealt > 0f) dealt = Mathf.Max(dealt, target.Health);
            if (PlayerHealthFloor > 0f && target.Team == Team.Player && dealt > 0f)
                dealt = Mathf.Min(dealt, Mathf.Max(0f, target.Health - PlayerHealthFloor * target.MaxHealth));
        }
    }
}
