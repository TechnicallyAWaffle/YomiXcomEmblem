using TacticsGame.Core;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// How an execution's blows look (ExecutionSystem): the ability's own effect (ActionDefinition.Visuals), with no windup shown; the
    /// hit and its number are those of any damage. Its projectiles, blasts, dashes and rushes are drawn as any others.
    /// </summary>
    public partial class CombatVfx
    {
        private void OnExecutionEvent(TimelineEvent evt, UnitView actor, UnitView target)
        {
            switch (evt.Type)
            {
                case TacticsGame.Core.EventType.ExecutionStarted:
                    if (target == null) break;
                    rings.Add(new RingFx { Center = target.transform.position, From = 3.5f, To = 0.4f, Width = 0.14f, Life = 0.4f, Color = HeavyColor, Segments = 48 });
                    Rays(Chest(target), HeavyColor, 1.8f, 0.3f);
                    break;
                case TacticsGame.Core.EventType.ExecutionHold:
                    if ((bool)evt.Payload) stunned.Add(evt.TargetId); else stunned.Remove(evt.TargetId);
                    break;
                case TacticsGame.Core.EventType.ExecutionStrike:
                {
                    if (target == null) break;
                    var s = (ExecutionStrikeInfo)evt.Payload;
                    ActionDefinition def;
                    defs.TryGetValue(s.ActionId, out def);
                    if (!s.Silent && actor != null && def != null) PlayResolve(def, actor, target, target.transform.position);
                    break;
                }
            }
        }

        /// <summary>Something slams into the ground or a wall in an execution: a shock ring and a cloud of dust.</summary>
        private bool PlayExecutionFx(FxInfo f)
        {
            if (f.Kind != "exec_crash") return false;
            float r = Mathf.Max(1f, f.Radius);
            rings.Add(new RingFx { Center = f.Center + Vector3.up * 0.05f, From = 0.4f, To = r * 1.2f, Width = 0.2f, Life = 0.4f, Color = HeavyColor, Segments = 48 });
            rings.Add(new RingFx { Center = f.Center + Vector3.up * 0.05f, From = 0.2f, To = r * 0.7f, Width = 0.1f, Life = 0.3f, Color = Color.white, Segments = 32 });
            Burst(puffs, f.Center + Vector3.up * 0.2f, 22, Palette.Dust, r * 0.7f, 0.5f, 0.8f, Vector3.up * 0.5f);
            Burst(sparks, f.Center + Vector3.up * 0.3f, 18, Color.Lerp(HeavyColor, Color.white, 0.3f), 6f, 0.12f, 0.4f, Vector3.up * 1.2f);
            return true;
        }
    }
}
