using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

namespace AlphaProject
{
    // Road-following route for the minimap navigation (CyberHud).
    // Builds a graph from every SplineRoadNetwork's splines (samples every few metres, joined where
    // roads meet or cross) and runs A* from the road nearest the player to the road nearest the goal.
    // Off-road legs at the start/end are straight lines. Falls back to a straight line when no road helps.
    public sealed class RoadNavigator
    {
        private const float SampleSpacing = 4f;      // metres between graph nodes along a road
        private const float LinkDistance = 4.5f;     // nodes of different roads closer than this are joined
        private const float MaxRoadGap = 70f;        // farther than this from any road -> no road routing
        private const float DirectBelow = 60f;       // goal this close -> straight line
        private const float CellSize = 10f;

        private readonly List<Vector3> nodes = new List<Vector3>();
        private readonly List<List<int>> links = new List<List<int>>();
        private readonly Dictionary<Vector2Int, List<int>> grid = new Dictionary<Vector2Int, List<int>>();
        private int builtForNetworks = -1;
        private float nextNetworkCheck;

        public readonly List<Vector3> Route = new List<Vector3>();
        public bool FollowsRoad { get; private set; }
        public float Length { get; private set; }

        private Vector3 lastFrom, lastGoal;
        private float nextRouteTime;

        // Recomputes the route when the player moved, the goal changed, or every couple of seconds.
        public void Update(Vector3 from, Vector3 goal)
        {
            EnsureGraph();
            bool moved = Flat(from - lastFrom).sqrMagnitude > 36f;
            bool goalChanged = Flat(goal - lastGoal).sqrMagnitude > 1f;
            if (Route.Count > 0 && !moved && !goalChanged && Time.unscaledTime < nextRouteTime)
            {
                if (Route.Count > 0) Route[0] = from; // keep the first leg attached to the player
                RecomputeLength();
                return;
            }
            lastFrom = from;
            lastGoal = goal;
            nextRouteTime = Time.unscaledTime + 2f;
            BuildRoute(from, goal);
        }

        private void BuildRoute(Vector3 from, Vector3 goal)
        {
            Route.Clear();
            FollowsRoad = false;
            float direct = Flat(goal - from).magnitude;
            int start = Nearest(from, out float startGap);
            int end = Nearest(goal, out float endGap);
            if (direct > DirectBelow && start >= 0 && end >= 0 && start != end
                && startGap <= MaxRoadGap && endGap <= MaxRoadGap && AStar(start, end, out List<int> path))
            {
                Route.Add(from);
                foreach (int index in path) Route.Add(nodes[index]);
                Route.Add(goal);
                RecomputeLength();
                // Use the road unless it is a silly detour compared with walking straight there.
                if (Length <= direct * 2.6f + 60f)
                {
                    FollowsRoad = true;
                    return;
                }
                Route.Clear();
            }
            Route.Add(from);
            Route.Add(goal);
            RecomputeLength();
        }

        private void RecomputeLength()
        {
            float length = 0f;
            for (int i = 1; i < Route.Count; i++) length += Flat(Route[i] - Route[i - 1]).magnitude;
            Length = length;
        }

        // Point about `ahead` metres along the route (for the turn hint).
        public Vector3 PointAhead(float ahead)
        {
            if (Route.Count == 0) return Vector3.zero;
            for (int i = 1; i < Route.Count; i++)
            {
                float segment = Flat(Route[i] - Route[i - 1]).magnitude;
                if (segment >= ahead) return Vector3.Lerp(Route[i - 1], Route[i], segment > .01f ? ahead / segment : 1f);
                ahead -= segment;
            }
            return Route[Route.Count - 1];
        }

        // ------------------------------------------------------------------ graph

        private void EnsureGraph()
        {
            if (builtForNetworks >= 0 && Time.unscaledTime < nextNetworkCheck) return;
            nextNetworkCheck = Time.unscaledTime + 5f;
            SplineRoadNetwork[] networks = Object.FindObjectsByType<SplineRoadNetwork>(FindObjectsSortMode.None);
            int signature = networks.Length;
            foreach (SplineRoadNetwork network in networks)
            {
                SplineContainer container = network.GetComponent<SplineContainer>();
                if (container != null) signature = signature * 31 + container.Splines.Count;
            }
            if (signature == builtForNetworks) return;
            builtForNetworks = signature;

            nodes.Clear();
            links.Clear();
            grid.Clear();
            var roadOf = new List<int>();
            int road = 0;
            foreach (SplineRoadNetwork network in networks)
            {
                SplineContainer container = network.GetComponent<SplineContainer>();
                if (container == null) continue;
                foreach (Spline spline in container.Splines)
                {
                    if (spline == null || spline.Count < 2) continue;
                    List<Vector3> samples = Sample(spline, container.transform);
                    int first = nodes.Count;
                    for (int i = 0; i < samples.Count; i++)
                    {
                        nodes.Add(samples[i]);
                        links.Add(new List<int>(3));
                        roadOf.Add(road);
                        AddToGrid(nodes.Count - 1);
                        if (i > 0) Link(first + i - 1, first + i);
                    }
                    if (spline.Closed && samples.Count > 2) Link(first, nodes.Count - 1);
                    road++;
                }
            }
            // Join roads where they meet or cross (endpoints on junctions, T-junctions, crossings).
            float linkSq = LinkDistance * LinkDistance;
            for (int a = 0; a < nodes.Count; a++)
            {
                Vector2Int cell = Cell(nodes[a]);
                for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!grid.TryGetValue(new Vector2Int(cell.x + dx, cell.y + dz), out List<int> bucket)) continue;
                    foreach (int b in bucket)
                        if (b > a && roadOf[a] != roadOf[b] && Flat(nodes[a] - nodes[b]).sqrMagnitude <= linkSq)
                            Link(a, b);
                }
            }
            Route.Clear(); // force a fresh route on the new graph
        }

        private static List<Vector3> Sample(Spline spline, Transform owner)
        {
            float rough = 0f;
            Vector3 previous = owner.TransformPoint((Vector3)spline.EvaluatePosition(0f));
            for (int i = 1; i <= 64; i++)
            {
                Vector3 p = owner.TransformPoint((Vector3)spline.EvaluatePosition(i / 64f));
                rough += Vector3.Distance(previous, p);
                previous = p;
            }
            int count = Mathf.Clamp(Mathf.CeilToInt(rough / SampleSpacing), 2, 3000);
            var samples = new List<Vector3>(count + 1);
            for (int i = 0; i <= count; i++)
                samples.Add(owner.TransformPoint((Vector3)spline.EvaluatePosition(i / (float)count)));
            return samples;
        }

        private void Link(int a, int b)
        {
            if (!links[a].Contains(b)) links[a].Add(b);
            if (!links[b].Contains(a)) links[b].Add(a);
        }

        private static Vector2Int Cell(Vector3 p) =>
            new Vector2Int(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));

        private void AddToGrid(int index)
        {
            Vector2Int cell = Cell(nodes[index]);
            if (!grid.TryGetValue(cell, out List<int> bucket)) grid[cell] = bucket = new List<int>();
            bucket.Add(index);
        }

        private int Nearest(Vector3 point, out float gap)
        {
            int best = -1;
            float bestSq = float.PositiveInfinity;
            Vector2Int cell = Cell(point);
            int reach = Mathf.CeilToInt(MaxRoadGap / CellSize);
            for (int dx = -reach; dx <= reach; dx++)
            for (int dz = -reach; dz <= reach; dz++)
            {
                if (!grid.TryGetValue(new Vector2Int(cell.x + dx, cell.y + dz), out List<int> bucket)) continue;
                foreach (int i in bucket)
                {
                    float sq = Flat(nodes[i] - point).sqrMagnitude;
                    if (sq < bestSq) { bestSq = sq; best = i; }
                }
            }
            gap = Mathf.Sqrt(bestSq);
            return best;
        }

        private bool AStar(int start, int goal, out List<int> path)
        {
            path = null;
            var cost = new Dictionary<int, float> { [start] = 0f };
            var cameFrom = new Dictionary<int, int>();
            var open = new SortedSet<(float, int)> { (Flat(nodes[goal] - nodes[start]).magnitude, start) };
            var closed = new HashSet<int>();
            int guard = 0;
            while (open.Count > 0 && guard++ < 200000)
            {
                var (_, current) = open.Min;
                open.Remove(open.Min);
                if (current == goal)
                {
                    path = new List<int> { goal };
                    while (cameFrom.TryGetValue(current, out int previous)) { current = previous; path.Add(current); }
                    path.Reverse();
                    return true;
                }
                if (!closed.Add(current)) continue;
                foreach (int next in links[current])
                {
                    if (closed.Contains(next)) continue;
                    float g = cost[current] + Flat(nodes[next] - nodes[current]).magnitude;
                    if (cost.TryGetValue(next, out float known) && g >= known) continue;
                    if (cost.ContainsKey(next)) open.Remove((known + Flat(nodes[goal] - nodes[next]).magnitude, next));
                    cost[next] = g;
                    cameFrom[next] = current;
                    open.Add((g + Flat(nodes[goal] - nodes[next]).magnitude, next));
                }
            }
            return false;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
