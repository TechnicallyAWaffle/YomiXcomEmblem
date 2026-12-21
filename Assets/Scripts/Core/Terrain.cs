using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>A raised, flat-topped block of ground (a ledge, a ridge, a crate stack): axis-aligned in XZ, its top at Height.</summary>
    public class TerrainBlock
    {
        public string Id;
        public float MinX, MinZ, MaxX, MaxZ;
        public float Height;

        public bool Contains(float x, float z) { return x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ; }
    }

    /// <summary>
    /// Ground heights sampled on a grid (a map built from a blockout: MapBuilderWindow's Convert Blockout): the top of the
    /// climbable geometry above each Cell x Cell square, starting at (MinX, MinZ), Width cells along X by Depth along Z, row
    /// by row along X. Outside it the ground is 0. Any shape works: slopes read as small steps, walls as ledges to jump.
    /// A floating platform (with room for a unit to stand under it) gives its cells a second, lower floor: Under, the
    /// ground beneath it (-1: none, the cell is solid down to the ground).
    /// </summary>
    [System.Serializable]
    public class HeightGrid
    {
        public float MinX, MinZ, Cell = 0.25f;
        public int Width, Depth;
        public float[] Heights = new float[0];
        [Tooltip("The floor under a floating platform, per cell (-1: none). Empty: no floating platforms.")]
        public float[] Under = new float[0];

        public bool IsEmpty { get { return Width <= 0 || Depth <= 0 || Heights == null || Heights.Length < Width * Depth; } }
        public bool HasUnder { get { return !IsEmpty && Under != null && Under.Length == Heights.Length; } }

        /// <summary>The cell index at (x, z), or -1 off the grid.</summary>
        public int IndexAt(float x, float z)
        {
            if (IsEmpty) return -1;
            int i = Mathf.FloorToInt((x - MinX) / Cell), j = Mathf.FloorToInt((z - MinZ) / Cell);
            if (i < 0 || j < 0 || i >= Width || j >= Depth) return -1;
            return j * Width + i;
        }

        /// <summary>The top of the cell at (x, z).</summary>
        public float At(float x, float z)
        {
            int k = IndexAt(x, z);
            return k < 0 ? 0f : Heights[k];
        }

        /// <summary>The floor under a floating platform at (x, z), or -1 if there is none.</summary>
        public float UnderAt(float x, float z)
        {
            if (!HasUnder) return -1f;
            int k = IndexAt(x, z);
            return k < 0 ? -1f : Under[k];
        }

        /// <summary>The centre of cell (i, j), at height 0.</summary>
        public Vector3 Center(int i, int j) { return new Vector3(MinX + (i + 0.5f) * Cell, 0f, MinZ + (j + 0.5f) * Cell); }

        /// <summary>Is any of it above the ground?</summary>
        public bool AnyRaised() { if (IsEmpty) return false; foreach (var h in Heights) if (h > 1e-3f) return true; return false; }
    }

    /// <summary>
    /// The arena's elevation as pure data, so the headless simulation knows how high the ground is anywhere. The ground
    /// is 0 except on top of TerrainBlocks and the Grid (a blockout's sampled heights); the highest wins where they overlap. A walk climbs at
    /// most StepHeight at once and jumps down anything lower (see BattleSimulation's movement). Fixed for the whole
    /// battle, so clones share it.
    /// </summary>
    public class TerrainMap
    {
        /// <summary>The most any unit steps up at once. Ledges higher than this can only be walked down (a small jump), not up.</summary>
        public const float StepHeight = 1.25f;
        /// <summary>What counts as a ledge for anyone not walking by choice: shoved off one higher than this a unit falls, shoved
        /// into one it stops as at a wall, and this far up it is in the air.</summary>
        public const float LowLedge = 0.5f;
        private TerrainLattice lattice;
        /// <summary>The ways around ledges, for the battle map whose walls 'flat' knows (built when first needed).</summary>
        public TerrainLattice LatticeFor(IPathService flat)
        {
            if (lattice == null || lattice.Flat != flat) lattice = new TerrainLattice(this, flat);
            return lattice;
        }

        /// <summary>The ground the map covers (XZ): the playable area and everything raised.</summary>
        public void Bounds(out Vector2 min, out Vector2 max)
        {
            min = AreaMin; max = AreaMax;
            foreach (var b in Blocks) { min = Vector2.Min(min, new Vector2(b.MinX, b.MinZ)); max = Vector2.Max(max, new Vector2(b.MaxX, b.MaxZ)); }
            if (Grid == null || Grid.IsEmpty) return;
            min = Vector2.Min(min, new Vector2(Grid.MinX, Grid.MinZ));
            max = Vector2.Max(max, new Vector2(Grid.MinX + Grid.Width * Grid.Cell, Grid.MinZ + Grid.Depth * Grid.Cell));
        }

        /// <summary>A jump takes JumpBaseSeconds plus JumpSecondsPerMeter for every meter of height it changes
        /// (was 0.25 + 0.12/m; 30% faster now).</summary>
        public const float JumpBaseSeconds = 0.25f / 1.3f;
        public const float JumpSecondsPerMeter = 0.12f / 1.3f;
        private const float SampleStep = 0.1f;   // how finely paths are scanned for edges

        public List<TerrainBlock> Blocks = new List<TerrainBlock>();
        /// <summary>A blockout map's sampled heights (null: none); where it and a block overlap, the higher wins.</summary>
        public HeightGrid Grid;
        /// <summary>The top of everything solid, cover and walls included (null: only the ground above): what a flying unit keeps
        /// clear of. Nothing stands on it.</summary>
        public HeightGrid Solids;
        /// <summary>The playable ground (XZ), for picking spots on it (reinforcement drops). Defaults to the Arena's 40 x 50 m.</summary>
        public Vector2 AreaMin = new Vector2(-20f, -25f), AreaMax = new Vector2(20f, 25f);

        public bool IsFlat { get { return Blocks.Count == 0 && (Grid == null || Grid.IsEmpty); } }

        /// <summary>A unit this far below a floor (or higher) stands on it; lower, it is on the floor under it.</summary>
        public const float FloorReach = StepHeight + 0.05f;

        /// <summary>
        /// The ground at p's XZ, for something at p's height: where a floating platform leaves a floor under it, a point
        /// at (or near, FloorReach) the platform's top is on the platform, and anything lower is on the floor under it.
        /// Elsewhere there is one ground, whatever p's height.
        /// </summary>
        public float HeightAt(Vector3 p)
        {
            float top = TopAt(p.x, p.z);
            float under = Grid != null ? Grid.UnderAt(p.x, p.z) : -1f;
            return under >= 0f && under < top && p.y + FloorReach < top ? under : top;
        }

        /// <summary>The highest ground at (x, z): a platform's top where there is one.</summary>
        public float TopAt(float x, float z)
        {
            float h = Grid != null ? Grid.At(x, z) : 0f;
            foreach (var b in Blocks)
                if (b.Height > h && b.Contains(x, z)) h = b.Height;
            return h;
        }

        /// <summary>The top of whatever is solid at (x, z): the ground, a platform, cover.</summary>
        public float SolidAt(float x, float z)
        {
            float top = TopAt(x, z);
            return Solids != null ? Mathf.Max(top, Solids.At(x, z)) : top;
        }

        /// <summary>The highest solid thing within 'radius' of 'p' (over the ground).</summary>
        public float SolidTop(Vector3 p, float radius)
        {
            if (IsFlat && Solids == null) return 0f;
            float top = SolidAt(p.x, p.z);
            int n = Mathf.CeilToInt(radius / SolidStep);
            for (int i = -n; i <= n; i++)
                for (int j = -n; j <= n; j++)
                {
                    float x = radius * i / Mathf.Max(1, n), z = radius * j / Mathf.Max(1, n);
                    if (x * x + z * z <= radius * radius + 1e-4f) top = Mathf.Max(top, SolidAt(p.x + x, p.z + z));
                }
            return top;
        }
        /// <summary>How finely solid things are looked for (m).</summary>
        public const float SolidStep = 0.25f;

        /// <summary>The point with its height set to the ground there (the floor it is at, see HeightAt).</summary>
        public Vector3 OnGround(Vector3 p) { return new Vector3(p.x, HeightAt(p), p.z); }

        /// <summary>
        /// A point the player picked (the cursor's hit on the map): on whichever floor is nearest its height, so the
        /// ground under a floating platform is that ground, not the platform's top, and the platform's side is its top.
        /// </summary>
        public Vector3 NearestFloor(Vector3 p)
        {
            float top = TopAt(p.x, p.z);
            float under = Grid != null ? Grid.UnderAt(p.x, p.z) : -1f;
            float h = under >= 0f && under < top && Mathf.Abs(p.y - under) < Mathf.Abs(p.y - top) ? under : top;
            return new Vector3(p.x, h, p.z);
        }

        /// <summary>
        /// Where going straight from a to b's XZ ends up, height and all: it follows the floor it is on, dropping off ledges
        /// and passing under floating platforms. (What is too high to climb is for the caller to stop at: TerrainPaths.)
        /// </summary>
        public Vector3 Follow(Vector3 a, Vector3 b)
        {
            if (IsFlat) return new Vector3(b.x, 0f, b.z);
            Vector3 cur = OnGround(a);
            float floor = cur.y;
            for (int guard = 0; guard < 32; guard++)
            {
                float edge = FirstEdge(cur, b, floor, false, out floor);
                if (edge < 0f) break;
                Vector3 dir = b - cur; dir.y = 0f; dir.Normalize();
                cur = OnGround(Level(cur + dir * edge, floor));
                floor = cur.y;
            }
            return OnGround(Level(b, floor));
        }

        public static float JumpSeconds(float heightChange) { return JumpBaseSeconds + JumpSecondsPerMeter * Mathf.Abs(heightChange); }

        /// <summary>How far a jump's arc rises above a straight line between its ends.</summary>
        public static float JumpArc(float heightChange) { return 0.35f + 0.5f * Mathf.Abs(heightChange); }

        /// <summary>A jump's height at k (0..1) from 'from' to 'to'.</summary>
        public static float JumpY(Vector3 from, Vector3 to, float k)
        {
            return Mathf.Lerp(from.y, to.y, k) + 4f * JumpArc(to.y - from.y) * k * (1f - k);
        }

        /// <summary>
        /// Distance along a-&gt;b (XZ) to the first ledge, walking the floor 'a' is on (at height 'floor'): where the ground
        /// rises or drops by more than StepHeight at once (climbsOnly: only a rise; drops are walked off). -1 if there is none.
        /// Slopes and stairs aren't ledges, however high they lead. Accurate to about a centimetre.
        /// </summary>
        /// <param name="ledge">How much at once counts (StepHeight, or LowLedge).</param>
        /// <param name="height">The floor right before that ledge; with none, the floor at b.</param>
        public float FirstEdge(Vector3 a, Vector3 b, float floor, bool climbsOnly, out float height, float ledge = StepHeight)
        {
            height = floor;
            if (IsFlat) { height = 0f; return -1f; }
            Vector3 d = b - a; d.y = 0f;
            float length = d.magnitude;
            if (length < 1e-5f) return -1f;
            d /= length;
            float prev = 0f;
            for (float s = Mathf.Min(SampleStep, length); ; s = Mathf.Min(s + SampleStep, length))
            {
                float h = HeightAt(Level(a + d * s, height));
                if (IsLedge(h - height, climbsOnly, ledge))
                {
                    float lo = prev, hi = s;
                    for (int i = 0; i < 8; i++)
                    {
                        float mid = (lo + hi) * 0.5f;
                        if (IsLedge(HeightAt(Level(a + d * mid, height)) - height, climbsOnly, ledge)) hi = mid; else lo = mid;
                    }
                    return hi;
                }
                height = h;
                if (s >= length) return -1f;
                prev = s;
            }
        }

        public float FirstEdge(Vector3 a, Vector3 b, float floor, bool climbsOnly = false, float ledge = StepHeight)
        {
            float height;
            return FirstEdge(a, b, floor, climbsOnly, out height, ledge);
        }

        private static bool IsLedge(float change, bool climbsOnly, float ledge) { return change > ledge || (!climbsOnly && change < -ledge); }

        /// <summary>p at height y (which floor a point is on goes by its height).</summary>
        public static Vector3 Level(Vector3 p, float y) { p.y = y; return p; }

        /// <summary>Seconds of jumping a walk along this path takes (on top of the walking itself).</summary>
        public float JumpSecondsAlong(IList<Vector3> path)
        {
            if (IsFlat || path == null) return 0f;
            float seconds = 0f;
            for (int i = 1; i < path.Count; i++)
            {
                Vector3 a = OnGround(path[i - 1]);
                float floor = a.y;
                for (int guard = 0; guard < 16; guard++)
                {
                    float edge = FirstEdge(a, path[i], floor, false, out floor);
                    if (edge < 0f) break;
                    Vector3 dir = path[i] - a; dir.y = 0f; dir.Normalize();
                    Vector3 over = OnGround(Level(a + dir * edge, floor));
                    seconds += JumpSeconds(over.y - floor);
                    a = over;
                    floor = a.y;
                }
            }
            return seconds;
        }

        /// <summary>A copy of the path for drawing: every corner on the ground, with a rise or drop at each edge it crosses.</summary>
        public List<Vector3> Drape(IList<Vector3> path)
        {
            var result = new List<Vector3>();
            if (path == null || path.Count == 0) return result;
            Vector3 a = OnGround(path[0]);
            result.Add(a);
            for (int i = 1; i < path.Count; i++)
            {
                float floor = a.y;
                for (int guard = 0; guard < 16; guard++)
                {
                    float edge = FirstEdge(a, path[i], floor, false, out floor, LowLedge);
                    if (edge < 0f) break;
                    Vector3 dir = path[i] - a; dir.y = 0f; dir.Normalize();
                    Vector3 at = a + dir * edge;
                    result.Add(Level(at, floor));
                    a = OnGround(Level(at, floor));
                    floor = a.y;
                    result.Add(a);
                }
                a = OnGround(path[i]);
                result.Add(a);
            }
            return result;
        }
    }

    /// <summary>
    /// Wraps the flat path service (the navmesh only covers the base ground: raised blocks are left out of the bake)
    /// with the terrain: queries go in at ground level and come back with real heights. Walks drop off ledges freely but
    /// climb nothing higher than TerrainMap.StepHeight: they go around it (TerrainLattice), or there is no path (getting up
    /// there takes a Transcended Move). Dashes (ClampDash) go up what a walk does; shoves and pulls (ClampShove) stop at any LowLedge. All can drop off one.
    /// </summary>
    public class TerrainPaths : IPathService
    {
        /// <summary>How far short of a higher ledge a dash or shove stops.</summary>
        public const float LedgeMargin = 0.35f;
        private const float SideRoom = 0.3f;    // how far off a ledge a walk keeps on either side of it...
        private const float EndRoom = 0.6f;     // ...except this near its ends, which may well be beside one

        public readonly IPathService Flat;
        private readonly TerrainMap terrain;

        public TerrainPaths(IPathService flat, TerrainMap terrain)
        {
            Flat = flat;
            this.terrain = terrain;
        }

        /// <summary>
        /// A walk from 'from' to 'to', each corner on the floor the walk is on there. 'to' is on the floor its height says
        /// (TerrainMap.HeightAt): the ground under a floating platform, or the platform's top. False if it can't be walked to.
        /// </summary>
        public bool TryGetPath(Vector3 from, Vector3 to, List<Vector3> pathOut)
        {
            if (!Flat.TryGetPath(Base(from), Base(to), pathOut)) return false;
            if (terrain.IsFlat)
            {
                for (int i = 0; i < pathOut.Count; i++) pathOut[i] = Base(pathOut[i]);
                return true;
            }
            from = terrain.OnGround(from);
            pathOut[0] = from;
            bool climbs = false, grazes = false;
            for (int i = 1; i < pathOut.Count && !climbs; i++)
            {
                Vector3 a = pathOut[i - 1];
                float h;
                climbs = terrain.FirstEdge(a, pathOut[i], a.y, true, out h) >= 0f;
                pathOut[i] = TerrainMap.Level(pathOut[i], h);
                if (!climbs) grazes |= !SidesClear(a, pathOut[i], i == 1 ? EndRoom : 0f, i == pathOut.Count - 1 ? EndRoom : 0f);
            }
            // The flat route's end is as near as walls let it get to 'to'; it counts on the floor 'to' is on.
            Vector3 end = pathOut[pathOut.Count - 1];
            Vector3 goal = terrain.OnGround(TerrainMap.Level(end, terrain.HeightAt(to)));
            if (Mathf.Abs(end.y - goal.y) > TerrainMap.StepHeight) climbs = true;   // it walked onto the other floor
            if (!climbs && !grazes) return true;
            var around = new List<Vector3>();
            if (!terrain.LatticeFor(Flat).TryGetPath(from, goal, around)) return !climbs;
            Straighten(around);
            pathOut.Clear();
            pathOut.AddRange(around);
            return true;
        }

        /// <summary>As near to 'to' as walking straight for it gets: up to the first ledge in the way. False if that is no nearer.</summary>
        public bool TryApproach(Vector3 from, Vector3 to, List<Vector3> pathOut)
        {
            if (!Flat.TryGetPath(Base(from), Base(to), pathOut)) return false;
            from = terrain.OnGround(from);
            pathOut[0] = from;
            for (int i = 1; i < pathOut.Count; i++)
            {
                Vector3 a = pathOut[i - 1], stop = Clamp(a, pathOut[i], LedgeMargin), gap = stop - pathOut[i];
                gap.y = 0f;
                pathOut[i] = stop;
                if (gap.sqrMagnitude > 1e-3f) pathOut.RemoveRange(i + 1, pathOut.Count - i - 1);
            }
            return (pathOut[pathOut.Count - 1] - from).sqrMagnitude > 0.2f * 0.2f;
        }

        /// <summary>Drop the corners a straight walk can do without.</summary>
        private void Straighten(List<Vector3> path)
        {
            for (int i = 0; i + 2 < path.Count; i++)
                for (int j = Mathf.Min(path.Count - 1, i + 40); j > i + 1; j--)
                {
                    float h;
                    Vector3 a = path[i], b = path[j];
                    if (terrain.FirstEdge(a, b, a.y, false, out h) >= 0f || Mathf.Abs(h - b.y) > 0.05f) continue;
                    if (!SidesClear(a, b, i == 0 ? EndRoom : 0f, j == path.Count - 1 ? EndRoom : 0f) || !TerrainLattice.Open(Flat, a, b)) continue;
                    path.RemoveRange(i + 1, j - i - 1);
                    break;
                }
        }

        /// <summary>No ledge to climb within SideRoom of the line a-b (leaving out the first 'skipA' and last 'skipB' of it)?</summary>
        private bool SidesClear(Vector3 a, Vector3 b, float skipA, float skipB)
        {
            Vector3 d = b - a; d.y = 0f;
            float length = d.magnitude;
            if (length <= skipA + skipB + 0.01f) return true;
            d /= length;
            Vector3 side = new Vector3(-d.z, 0f, d.x) * SideRoom;
            float h;
            terrain.FirstEdge(a, a + d * skipA, a.y, true, out h);
            Vector3 from = TerrainMap.Level(a + d * skipA, h), to = b - d * skipB;
            return terrain.FirstEdge(from + side, to + side, h, true) < 0f && terrain.FirstEdge(from - side, to - side, h, true) < 0f;
        }

        public Vector3 ClampDash(Vector3 from, Vector3 desired) { return Clamp(from, desired, LedgeMargin); }

        /// <summary>Like ClampDash, but shoved or pulled: any rise over LowLedge stops it.</summary>
        public Vector3 ClampShove(Vector3 from, Vector3 desired) { return Clamp(from, desired, LedgeMargin, TerrainMap.LowLedge); }

        /// <summary>Like ClampDash, but walking: right up to a ledge.</summary>
        public Vector3 ClampWalk(Vector3 from, Vector3 desired) { return Clamp(from, desired, 0.02f); }

        private Vector3 Clamp(Vector3 from, Vector3 desired, float margin, float ledge = TerrainMap.StepHeight)
        {
            Vector3 to = Flat.ClampDash(Base(from), Base(desired));
            float edge = terrain.FirstEdge(from, to, terrain.HeightAt(from), true, ledge);
            if (edge >= 0f)
            {
                Vector3 dir = to - from; dir.y = 0f; dir.Normalize();
                to = from + dir * Mathf.Max(0f, edge - margin);
            }
            return terrain.Follow(from, to);
        }

        private static Vector3 Base(Vector3 p) { return new Vector3(p.x, 0f, p.z); }
    }
}
