using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Navmesh pathing for the simulation. Requires a baked NavMesh in the scene. Raised ground is left out of the bake
    /// (MapLoader): the navmesh runs on underneath it and the simulation adds the height, so a point up on a block finds
    /// the navmesh straight below it (OnMesh), however tall the block.
    /// </summary>
    public class NavMeshPathService : IPathService
    {
        private readonly NavMeshPath scratch = new NavMeshPath();

        public bool TryGetPath(Vector3 from, Vector3 to, List<Vector3> pathOut)
        {
            pathOut.Clear();
            NavMeshHit hitFrom, hitTo;
            if (!OnMesh(from, out hitFrom)) return false;
            if (!OnMesh(to, out hitTo)) return false;
            if (!NavMesh.CalculatePath(hitFrom.position, hitTo.position, NavMesh.AllAreas, scratch)) return false;
            if (scratch.status != NavMeshPathStatus.PathComplete && scratch.status != NavMeshPathStatus.PathPartial) return false;
            pathOut.AddRange(scratch.corners);
            if (pathOut.Count == 1) pathOut.Add(pathOut[0]);   // from and to on the same spot (a teleport's landing check)
            return pathOut.Count >= 2;
        }

        public Vector3 ClampDash(Vector3 from, Vector3 desired)
        {
            NavMeshHit start, hit;
            float up = OnMesh(from, out start) ? from.y - start.position.y : 0f;   // up on raised ground: run the check on the navmesh below
            Vector3 lift = Vector3.up * Mathf.Max(0f, up);
            if (NavMesh.Raycast(from - lift, desired - lift, out hit, NavMesh.AllAreas)) return hit.position + lift;   // stopped at a navmesh edge
            return desired;
        }

        /// <summary>How far below a point the navmesh is looked for (the tallest raised ground), and the step it is looked for in.</summary>
        public const float ReachDown = 40f, Probe = 2f;

        /// <summary>The navmesh at or below 'p': near it first, then straight down (never off to the side by more than Probe).</summary>
        private static bool OnMesh(Vector3 p, out NavMeshHit hit)
        {
            if (NavMesh.SamplePosition(p, out hit, Probe, NavMesh.AllAreas)) return true;
            for (float down = Probe * 1.5f; down <= ReachDown; down += Probe * 1.5f)
                if (NavMesh.SamplePosition(p - Vector3.up * down, out hit, Probe, NavMesh.AllAreas)) return true;
            return false;
        }
    }
}
