using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Where a unit can walk on a map with height changes, as a grid of points over every floor of it: from each, the
    /// neighbours it can step to (no wall between, nothing higher than TerrainMap.StepHeight to climb; dropping off a ledge is
    /// fine). It finds the ways around ledges that the flat path service knows nothing of. Built once per battle map, the first
    /// time a straight route runs into a ledge (TerrainMap.LatticeFor).
    /// </summary>
    public class TerrainLattice
    {
        public const float Cell = 0.5f;
        private const float LedgeCost = 0.6f;     // extra cost of a point right beside a ledge it can't climb: routes keep a little off them
        private const float DropCost = 1.5f;      // ...and of a drop: it takes a moment
        private static readonly int[] Di = { 1, 0, -1, 0, 1, -1, -1, 1 }, Dj = { 0, 1, 0, -1, 1, 1, -1, -1 };

        public readonly IPathService Flat;
        private readonly TerrainMap terrain;
        private readonly float minX, minZ;
        private readonly int width, depth;
        // A node is a cell and a floor: 2 * cell the upper one, 2 * cell + 1 the one under a floating platform.
        private readonly float[] height;
        private readonly int[] next;      // 8 per node: the node a step that way leads to, -1 none
        private readonly bool[] beside;   // has a ledge it can't climb next to it
        private readonly int[] region;    // points that can all reach each other
        private readonly List<HashSet<int>> below = new List<HashSet<int>>();   // region -> every region that can be dropped into from it (however many drops)

        // A search's state, reused: entries count only with the current stamp.
        private readonly float[] cost;
        private readonly int[] from, seen;
        private int stamp;
        private readonly List<KeyValuePair<float, int>> heap = new List<KeyValuePair<float, int>>();

        public TerrainLattice(TerrainMap terrain, IPathService flat)
        {
            this.terrain = terrain;
            Flat = flat;
            Vector2 min, max;
            terrain.Bounds(out min, out max);
            minX = min.x - Cell; minZ = min.y - Cell;
            width = Mathf.CeilToInt((max.x - minX) / Cell) + 1;
            depth = Mathf.CeilToInt((max.y - minZ) / Cell) + 1;
            int nodes = width * depth * 2;
            height = new float[nodes];
            next = new int[nodes * 8];
            beside = new bool[nodes];
            region = new int[nodes];
            cost = new float[nodes];
            from = new int[nodes];
            seen = new int[nodes];
            for (int n = 0; n < nodes; n++) height[n] = FloorOf(n);
            for (int n = 0; n < nodes * 8; n++) next[n] = -1;
            for (int n = 0; n < nodes; n++) if (height[n] >= 0f) for (int d = 0; d < 4; d++) next[n * 8 + d] = Step(n, d);
            // Diagonals only where both ways around the corner are open: no cutting across it.
            for (int n = 0; n < nodes; n++)
            {
                if (height[n] < 0f) continue;
                for (int d = 4; d < 8; d++)
                {
                    int a = d - 4, b = (d - 3) % 4;
                    int na = next[n * 8 + a], nb = next[n * 8 + b];
                    if (na < 0 || nb < 0) continue;
                    int ab = next[na * 8 + b];
                    if (ab >= 0 && ab == next[nb * 8 + a]) next[n * 8 + d] = ab;
                }
            }
            FindRegions();
        }

        /// <summary>A floor's height at node n, or -1 if there is no such floor there.</summary>
        private float FloorOf(int n)
        {
            Vector3 c = Center(n);
            if (n % 2 == 0) return terrain.TopAt(c.x, c.z);
            float under = terrain.Grid != null ? terrain.Grid.UnderAt(c.x, c.z) : -1f;
            return under >= 0f && under < terrain.TopAt(c.x, c.z) ? under : -1f;
        }

        private Vector3 Center(int n)
        {
            int c = n / 2;
            return new Vector3(minX + (c % width + 0.5f) * Cell, 0f, minZ + (c / width + 0.5f) * Cell);
        }

        private Vector3 Point(int n) { return TerrainMap.Level(Center(n), height[n]); }

        /// <summary>The node one step from 'n' in direction d (0..3), or -1: a wall, a climb, or the map's edge.</summary>
        private int Step(int n, int d)
        {
            int c = n / 2, i = c % width + Di[d], j = c / width + Dj[d];
            if (i < 0 || j < 0 || i >= width || j >= depth) return -1;
            int to = (j * width + i) * 2;
            Vector3 a = Point(n), b = Center(to);
            float h;
            if (terrain.FirstEdge(a, b, a.y, true, out h) >= 0f) { beside[n] = true; return -1; }
            if (!Open(Flat, a, b)) return -1;
            return height[to + 1] >= 0f && Mathf.Abs(height[to + 1] - h) < Mathf.Abs(height[to] - h) ? to + 1 : to;
        }

        /// <summary>No wall between a and b (heights don't count)?</summary>
        public static bool Open(IPathService flat, Vector3 a, Vector3 b)
        {
            a.y = b.y = 0f;
            return (flat.ClampDash(a, b) - b).sqrMagnitude < 1e-4f;
        }

        private void FindRegions()
        {
            // Points linked both ways, flooded together; then what each such region drops into.
            for (int n = 0; n < region.Length; n++) region[n] = -1;
            var queue = new Queue<int>();
            for (int s = 0; s < region.Length; s++)
            {
                if (height[s] < 0f || region[s] >= 0) continue;
                int id = below.Count;
                below.Add(new HashSet<int>());
                region[s] = id;
                queue.Enqueue(s);
                while (queue.Count > 0)
                {
                    int n = queue.Dequeue();
                    for (int d = 0; d < 4; d++)
                    {
                        int to = next[n * 8 + d];
                        if (to >= 0 && region[to] < 0 && next[to * 8 + (d + 2) % 4] == n) { region[to] = id; queue.Enqueue(to); }
                    }
                }
            }
            for (int n = 0; n < region.Length; n++)
                for (int d = 0; d < 4; d++)
                {
                    int to = next[n * 8 + d];
                    if (to >= 0 && region[to] != region[n]) below[region[n]].Add(region[to]);
                }
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (var set in below)
                    foreach (int r in new List<int>(set))
                        foreach (int further in below[r]) grew |= set.Add(further);
            }
        }

        /// <summary>The points right around 'p' (on its floor) that a straight step links to it: from it, or (arriving) to it.</summary>
        private void Around(Vector3 p, bool arriving, List<int> result)
        {
            result.Clear();
            int ci = Mathf.FloorToInt((p.x - minX) / Cell), cj = Mathf.FloorToInt((p.z - minZ) / Cell);
            for (int j = cj - 1; j <= cj + 1; j++)
                for (int i = ci - 1; i <= ci + 1; i++)
                {
                    if (i < 0 || j < 0 || i >= width || j >= depth) continue;
                    for (int layer = 0; layer < 2; layer++)
                    {
                        int n = (j * width + i) * 2 + layer;
                        if (height[n] < 0f) continue;
                        Vector3 a = arriving ? Point(n) : p, b = arriving ? p : Point(n);
                        float h;
                        if (terrain.FirstEdge(a, b, a.y, false, out h) >= 0f || Mathf.Abs(h - b.y) > TerrainMap.StepHeight || !Open(Flat, a, b)) continue;
                        result.Add(n);
                    }
                }
        }

        private readonly List<int> starts = new List<int>(), ends = new List<int>();

        /// <summary>The way on foot from 'a' to 'b' (both on their floors), or false if there is none.</summary>
        public bool TryGetPath(Vector3 a, Vector3 b, List<Vector3> pathOut)
        {
            Around(a, false, starts);
            Around(b, true, ends);
            bool linked = false;
            foreach (int s in starts) foreach (int e in ends) linked |= region[s] == region[e] || below[region[s]].Contains(region[e]);
            if (!linked) return false;

            stamp++;
            heap.Clear();
            Vector3 goal = b; goal.y = 0f;
            foreach (int s in starts) Reach(s, -1, Vector3.Distance(a, Point(s)), goal);
            int found = -1;
            while (heap.Count > 0 && found < 0)
            {
                var top = Pop();
                int n = top.Value;
                float c = cost[n];
                if (top.Key > c + Guess(n, goal) + 1e-4f) continue;   // since reached a shorter way
                if (ends.Contains(n)) { found = n; break; }
                for (int d = 0; d < 8; d++)
                {
                    int to = next[n * 8 + d];
                    if (to < 0) continue;
                    float step = d < 4 ? Cell : Cell * 1.41421f;
                    if (beside[to]) step += LedgeCost * Cell;
                    if (height[n] - height[to] > TerrainMap.StepHeight) step += DropCost;
                    Reach(to, n, c + step, goal);
                }
            }
            if (found < 0) return false;
            pathOut.Clear();
            pathOut.Add(b);
            for (int n = found, prev = -1; n >= 0; prev = n, n = from[n])
            {
                bool straight = prev >= 0 && from[n] >= 0 && (Center(prev) - Center(n) - (Center(n) - Center(from[n]))).sqrMagnitude < 1e-4f;
                if (!straight) pathOut.Add(Point(n));   // only where it turns
            }
            pathOut.Add(a);
            pathOut.Reverse();
            return true;
        }

        private float Guess(int n, Vector3 goal) { return Vector3.Distance(Center(n), goal); }

        private void Reach(int n, int via, float c, Vector3 goal)
        {
            if (seen[n] == stamp && cost[n] <= c) return;
            seen[n] = stamp; cost[n] = c; from[n] = via;
            heap.Add(new KeyValuePair<float, int>(c + Guess(n, goal), n));
            for (int i = heap.Count - 1; i > 0;)
            {
                int p = (i - 1) / 2;
                if (!Before(heap[i], heap[p])) break;
                var t = heap[i]; heap[i] = heap[p]; heap[p] = t;
                i = p;
            }
        }

        private KeyValuePair<float, int> Pop()
        {
            var top = heap[0];
            int last = heap.Count - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);
            for (int i = 0; ;)
            {
                int l = i * 2 + 1, r = l + 1, m = i;
                if (l < last && Before(heap[l], heap[m])) m = l;
                if (r < last && Before(heap[r], heap[m])) m = r;
                if (m == i) return top;
                var t = heap[i]; heap[i] = heap[m]; heap[m] = t;
                i = m;
            }
        }

        private static bool Before(KeyValuePair<float, int> a, KeyValuePair<float, int> b) { return a.Key != b.Key ? a.Key < b.Key : a.Value < b.Value; }
    }
}
