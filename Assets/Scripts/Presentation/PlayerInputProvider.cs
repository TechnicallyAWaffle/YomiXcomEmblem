using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Whatever collects the player's orders (UI, hotkeys, gamepad). The BattleController hands it the
    /// pending decisions while the world is held; call sim.SubmitCommand / sim.SubmitDodgeDash for each,
    /// then onComplete(). Build your real UI as a subclass of this (one class per file, file name = class name).
    /// Abstract, so it cannot be added to a GameObject itself; add a concrete subclass instead.
    /// </summary>
    public abstract class PlayerInputProvider : MonoBehaviour
    {
        public abstract void RequestDecisions(BattleSimulation sim, IReadOnlyList<DecisionRequest> requests, System.Action onComplete);

        /// <summary>
        /// Answer every one of 'requests' without the player (a tutorial waiting out the squad's turns), sending the orders:
        /// true if all were answered (none is sent unless all are). The battle then plays on without holding for them, so
        /// the clock doesn't stop at each one.
        /// </summary>
        public virtual bool TryAnswerAll(BattleSimulation sim, IReadOnlyList<DecisionRequest> requests) { return false; }

        /// <summary>The battle ended while orders were being given (the dev menu's win or lose): drop them without calling back.</summary>
        public virtual void CancelDecisions() { }
    }
}