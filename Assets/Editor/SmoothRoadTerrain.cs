using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace AlphaProject.Editor
{
    /// <summary>Grades only the terrain beneath the spline roads and blends it into the surrounding ground.</summary>
    public static class SmoothRoadTerrain
    {
        private const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
        private const float PathSampleMeters = 4f;
        private const float GradeSmoothingMeters = 24f;
        private const float MaximumGrade = 0.08f;
        private const float SurfaceClearance = 0.25f;

        private sealed class RoadPath
        {
            public Vector3[] positions;
            public float[] distances;
            public float[] grades;
            public float width;
            public bool closed;
        }

        private sealed class TerrainWork
        {
            public Terrain terrain;
            public TerrainData data;
            public Vector3 origin;
            public Vector3 size;
            public int resolution;
            public float spacingX;
            public float spacingZ;
            public float[,] heights;
            public float[,] bestWeight;
            public float[,] target;
            public float[,] targetWeight;
            public int changed;
        }

        [MenuItem("Alpha Project/Roads/Smooth Terrain Under Roads")]
        public static void Bake()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                throw new InvalidOperationException("Open ExplorationBlockout before smoothing its road terrain.");

            SplineRoadNetwork network = UnityEngine.Object.FindAnyObjectByType<SplineRoadNetwork>();
            if (network == null) throw new InvalidOperationException("Spline Road Network is missing.");
            SplineContainer container = network.GetComponent<SplineContainer>();
            if (container == null) throw new InvalidOperationException("Spline Container is missing.");

            var terrainList = new List<Terrain>();
            foreach (Terrain terrain in Terrain.activeTerrains)
                if (terrain != null && terrain.gameObject.scene == scene && terrain.terrainData != null)
                    terrainList.Add(terrain);
            if (terrainList.Count == 0) throw new InvalidOperationException("No active terrain tiles are in this scene.");

            var settings = new SerializedObject(network);
            SerializedProperty widths = settings.FindProperty("splineWidths");
            float defaultWidth = settings.FindProperty("roadWidth").floatValue;
            var paths = new List<RoadPath>();
            for (int index = 0; index < container.Splines.Count; index++)
            {
                float width = index < widths.arraySize && widths.GetArrayElementAtIndex(index).floatValue >= 0.1f
                    ? widths.GetArrayElementAtIndex(index).floatValue : defaultWidth;
                RoadPath path = BuildPath(container.transform, container.Splines[index], width, terrainList);
                if (path != null) paths.Add(path);
            }
            if (paths.Count == 0) throw new InvalidOperationException("No valid road splines were found.");
            MatchJunctionHeights(paths);
            MatchCrossingHeights(paths);

            AssetDatabase.SaveAssets();
            BackupAssets(scene.path, terrainList);

            int totalChanged = 0;
            foreach (Terrain terrain in terrainList)
            {
                TerrainWork work = Prepare(terrain);
                foreach (RoadPath path in paths) ApplyPath(work, path);
                if (work.changed == 0) continue;

                Undo.RegisterCompleteObjectUndo(work.data, "Smooth terrain under roads");
                for (int z = 0; z < work.resolution; z++)
                {
                    for (int x = 0; x < work.resolution; x++)
                    {
                        float weight = work.bestWeight[z, x];
                        if (weight <= 0f) continue;
                        float originalWorldY = work.origin.y + work.heights[z, x] * work.size.y;
                        float blendedWorldY = Mathf.Lerp(originalWorldY,
                            work.target[z, x] / work.targetWeight[z, x], weight);
                        work.heights[z, x] = Mathf.Clamp01((blendedWorldY - work.origin.y) / work.size.y);
                    }
                }
                work.data.SetHeights(0, 0, work.heights);
                EditorUtility.SetDirty(work.data);
                terrain.Flush();
                totalChanged += work.changed;
            }

            AssetDatabase.SaveAssets();
            network.Rebuild();
            SceneView.RepaintAll();
            Debug.Log($"Smoothed terrain beneath {paths.Count} road splines across {terrainList.Count} terrain tiles ({totalChanged} height samples). ");
        }

        private static RoadPath BuildPath(Transform roadTransform, Spline spline, float width, List<Terrain> terrains)
        {
            if (spline == null || spline.Count < 2 || spline.GetLength() < 0.01f) return null;
            float length = spline.GetLength();
            int count = Mathf.Max(2, Mathf.CeilToInt(length / PathSampleMeters) + 1);
            var path = new RoadPath
            {
                positions = new Vector3[count],
                distances = new float[count],
                grades = new float[count],
                width = width,
                closed = spline.Closed
            };
            var ground = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / (count - 1);
                Vector3 world = roadTransform.TransformPoint((Vector3)spline.EvaluatePosition(t));
                path.positions[i] = world;
                if (i > 0)
                    path.distances[i] = path.distances[i - 1] +
                        Vector3.Distance(path.positions[i - 1], world);
                ground[i] = TerrainHeight(world, terrains, out float height) ? height : world.y;
            }

            for (int i = 0; i < count; i++)
            {
                float weightedHeight = 0f;
                float totalWeight = 0f;
                for (int j = i; j >= 0 && path.distances[i] - path.distances[j] <= GradeSmoothingMeters; j--)
                {
                    float weight = 1f - (path.distances[i] - path.distances[j]) / GradeSmoothingMeters;
                    weightedHeight += ground[j] * weight;
                    totalWeight += weight;
                }
                for (int j = i + 1; j < count && path.distances[j] - path.distances[i] <= GradeSmoothingMeters; j++)
                {
                    float weight = 1f - (path.distances[j] - path.distances[i]) / GradeSmoothingMeters;
                    weightedHeight += ground[j] * weight;
                    totalWeight += weight;
                }
                path.grades[i] = weightedHeight / totalWeight + SurfaceClearance;
            }
            LimitGrade(path);
            return path;
        }

        private static void LimitGrade(RoadPath path)
        {
            for (int i = 1; i < path.grades.Length; i++)
                path.grades[i] = Mathf.Max(path.grades[i], path.grades[i - 1] -
                    MaximumGrade * (path.distances[i] - path.distances[i - 1]));
            for (int i = path.grades.Length - 2; i >= 0; i--)
                path.grades[i] = Mathf.Max(path.grades[i], path.grades[i + 1] -
                    MaximumGrade * (path.distances[i + 1] - path.distances[i]));
        }

        private static void MatchJunctionHeights(List<RoadPath> paths)
        {
            var endpoints = new List<(RoadPath path, bool start, Vector3 position)>();
            foreach (RoadPath path in paths)
            {
                if (path.closed) continue;
                endpoints.Add((path, true, path.positions[0]));
                endpoints.Add((path, false, path.positions[path.positions.Length - 1]));
            }
            var handled = new HashSet<int>();
            for (int i = 0; i < endpoints.Count; i++)
            {
                if (handled.Contains(i)) continue;
                var group = new List<int> { i };
                handled.Add(i);
                for (int j = i + 1; j < endpoints.Count; j++)
                {
                    if (handled.Contains(j) || Vector3.Distance(endpoints[i].position, endpoints[j].position) > 0.25f)
                        continue;
                    group.Add(j);
                    handled.Add(j);
                }
                if (group.Count < 2) continue;
                float commonHeight = float.NegativeInfinity;
                foreach (int member in group)
                {
                    var endpoint = endpoints[member];
                    int index = endpoint.start ? 0 : endpoint.path.grades.Length - 1;
                    commonHeight = Mathf.Max(commonHeight, endpoint.path.grades[index]);
                }
                foreach (int member in group)
                {
                    var endpoint = endpoints[member];
                    RoadPath path = endpoint.path;
                    float endDistance = endpoint.start ? 0f : path.distances[path.distances.Length - 1];
                    float adjustment = commonHeight - path.grades[endpoint.start ? 0 : path.grades.Length - 1];
                    for (int sample = 0; sample < path.grades.Length; sample++)
                    {
                        float fromEnd = Mathf.Abs(path.distances[sample] - endDistance);
                        if (fromEnd > GradeSmoothingMeters) continue;
                        float weight = 1f - fromEnd / GradeSmoothingMeters;
                        path.grades[sample] += adjustment * weight;
                    }
                }
            }
        }

        private static void MatchCrossingHeights(List<RoadPath> paths)
        {
            for (int first = 0; first < paths.Count; first++)
            {
                RoadPath a = paths[first];
                for (int ai = 0; ai < a.positions.Length - 1; ai++)
                {
                    for (int bi = ai + 2; bi < a.positions.Length - 1; bi++)
                        MatchSegmentCrossing(a, ai, a, bi);
                }
                for (int second = first + 1; second < paths.Count; second++)
                {
                    RoadPath b = paths[second];
                    for (int ai = 0; ai < a.positions.Length - 1; ai++)
                    {
                        for (int bi = 0; bi < b.positions.Length - 1; bi++)
                            MatchSegmentCrossing(a, ai, b, bi);
                    }

                    MatchEndpointToPath(a, true, b);
                    MatchEndpointToPath(a, false, b);
                    MatchEndpointToPath(b, true, a);
                    MatchEndpointToPath(b, false, a);
                }
            }
            foreach (RoadPath path in paths) LimitGrade(path);
        }

        private static void MatchSegmentCrossing(RoadPath a, int ai, RoadPath b, int bi)
        {
            Vector2 a0 = ToXZ(a.positions[ai]);
            Vector2 ad = ToXZ(a.positions[ai + 1]) - a0;
            Vector2 b0 = ToXZ(b.positions[bi]);
            Vector2 bd = ToXZ(b.positions[bi + 1]) - b0;
            float divisor = ad.x * bd.y - ad.y * bd.x;
            if (Mathf.Abs(divisor) < 0.0001f) return;
            Vector2 between = b0 - a0;
            float at = (between.x * bd.y - between.y * bd.x) / divisor;
            float bt = (between.x * ad.y - between.y * ad.x) / divisor;
            if (at < 0f || at > 1f || bt < 0f || bt > 1f) return;
            MatchAt(a, ai, at, b, bi, bt);
        }

        private static void MatchEndpointToPath(RoadPath endpointPath, bool start, RoadPath other)
        {
            if (endpointPath.closed) return;
            int endpoint = start ? 0 : endpointPath.positions.Length - 1;
            Vector2 point = ToXZ(endpointPath.positions[endpoint]);
            float nearest = 1.5f;
            int nearestSegment = -1;
            float nearestT = 0f;
            for (int segment = 0; segment < other.positions.Length - 1; segment++)
            {
                Vector2 a = ToXZ(other.positions[segment]);
                Vector2 delta = ToXZ(other.positions[segment + 1]) - a;
                if (delta.sqrMagnitude < 0.0001f) continue;
                float t = Mathf.Clamp01(Vector2.Dot(point - a, delta) / delta.sqrMagnitude);
                float distance = Vector2.Distance(point, a + delta * t);
                if (distance >= nearest) continue;
                nearest = distance;
                nearestSegment = segment;
                nearestT = t;
            }
            if (nearestSegment >= 0)
                MatchAt(endpointPath, start ? 0 : endpoint - 1, start ? 0f : 1f,
                    other, nearestSegment, nearestT);
        }

        private static void MatchAt(RoadPath a, int ai, float at, RoadPath b, int bi, float bt)
        {
            float aDistance = Mathf.Lerp(a.distances[ai], a.distances[ai + 1], at);
            float bDistance = Mathf.Lerp(b.distances[bi], b.distances[bi + 1], bt);
            float aHeight = Mathf.Lerp(a.grades[ai], a.grades[ai + 1], at);
            float bHeight = Mathf.Lerp(b.grades[bi], b.grades[bi + 1], bt);
            float commonHeight = Mathf.Max(aHeight, bHeight);
            RaiseNear(a, aDistance, commonHeight - aHeight);
            RaiseNear(b, bDistance, commonHeight - bHeight);
        }

        private static void RaiseNear(RoadPath path, float distance, float amount)
        {
            if (amount <= 0.001f) return;
            for (int sample = 0; sample < path.grades.Length; sample++)
            {
                float fromJunction = Mathf.Abs(path.distances[sample] - distance);
                if (fromJunction >= GradeSmoothingMeters) continue;
                path.grades[sample] += amount * (1f - fromJunction / GradeSmoothingMeters);
            }
        }

        private static Vector2 ToXZ(Vector3 point) => new Vector2(point.x, point.z);

        private static bool TerrainHeight(Vector3 world, List<Terrain> terrains, out float height)
        {
            foreach (Terrain terrain in terrains)
            {
                Vector3 origin = terrain.GetPosition();
                Vector3 size = terrain.terrainData.size;
                if (world.x < origin.x || world.x > origin.x + size.x ||
                    world.z < origin.z || world.z > origin.z + size.z) continue;
                height = origin.y + terrain.terrainData.GetInterpolatedHeight(
                    (world.x - origin.x) / size.x, (world.z - origin.z) / size.z);
                return true;
            }
            height = 0f;
            return false;
        }

        private static TerrainWork Prepare(Terrain terrain)
        {
            TerrainData data = terrain.terrainData;
            int resolution = data.heightmapResolution;
            Vector3 size = data.size;
            return new TerrainWork
            {
                terrain = terrain,
                data = data,
                origin = terrain.GetPosition(),
                size = size,
                resolution = resolution,
                spacingX = size.x / (resolution - 1),
                spacingZ = size.z / (resolution - 1),
                heights = data.GetHeights(0, 0, resolution, resolution),
                bestWeight = new float[resolution, resolution],
                target = new float[resolution, resolution],
                targetWeight = new float[resolution, resolution]
            };
        }

        private static void ApplyPath(TerrainWork work, RoadPath path)
        {
            float halfWidth = path.width * 0.5f;
            float shoulder = Mathf.Clamp(path.width * 0.3f, 3f, 8f);
            float reach = halfWidth + shoulder;
            var pathDistance = new float[work.resolution, work.resolution];
            var pathWeight = new float[work.resolution, work.resolution];
            var pathTarget = new float[work.resolution, work.resolution];
            for (int segment = 0; segment < path.positions.Length - 1; segment++)
            {
                Vector3 a = path.positions[segment];
                Vector3 b = path.positions[segment + 1];
                int minX = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - reach - work.origin.x) / work.spacingX));
                int maxX = Mathf.Min(work.resolution - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + reach - work.origin.x) / work.spacingX));
                int minZ = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.z, b.z) - reach - work.origin.z) / work.spacingZ));
                int maxZ = Mathf.Min(work.resolution - 1, Mathf.CeilToInt((Mathf.Max(a.z, b.z) + reach - work.origin.z) / work.spacingZ));
                if (minX > maxX || minZ > maxZ) continue;

                Vector2 start = new Vector2(a.x, a.z);
                Vector2 delta = new Vector2(b.x - a.x, b.z - a.z);
                float lengthSquared = delta.sqrMagnitude;
                if (lengthSquared < 0.0001f) continue;
                for (int z = minZ; z <= maxZ; z++)
                {
                    float worldZ = work.origin.z + z * work.spacingZ;
                    for (int x = minX; x <= maxX; x++)
                    {
                        float worldX = work.origin.x + x * work.spacingX;
                        Vector2 fromStart = new Vector2(worldX - a.x, worldZ - a.z);
                        float t = Mathf.Clamp01(Vector2.Dot(fromStart, delta) / lengthSquared);
                        float distance = Vector2.Distance(start + delta * t, new Vector2(worldX, worldZ));
                        if (distance > reach) continue;
                        float weight = distance <= halfWidth ? 1f :
                            1f - Mathf.SmoothStep(0f, 1f, (distance - halfWidth) / shoulder);
                        if (pathWeight[z, x] > 0f && distance >= pathDistance[z, x]) continue;
                        pathWeight[z, x] = weight;
                        pathDistance[z, x] = distance;
                        pathTarget[z, x] = Mathf.Lerp(path.grades[segment], path.grades[segment + 1], t) - SurfaceClearance;
                    }
                }
            }
            for (int z = 0; z < work.resolution; z++)
            {
                for (int x = 0; x < work.resolution; x++)
                {
                    float weight = pathWeight[z, x];
                    if (weight <= 0f) continue;
                    if (work.bestWeight[z, x] == 0f) work.changed++;
                    work.bestWeight[z, x] = Mathf.Max(work.bestWeight[z, x], weight);
                    work.target[z, x] += pathTarget[z, x] * weight;
                    work.targetWeight[z, x] += weight;
                }
            }
        }

        private static void BackupAssets(string scenePath, List<Terrain> terrains)
        {
            string directory = Path.Combine("Tools", "RoadTerrainBackup", "before-smoothing-" +
                DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(directory);
            File.Copy(scenePath, Path.Combine(directory, Path.GetFileName(scenePath)), true);
            var copied = new HashSet<string>();
            foreach (Terrain terrain in terrains)
            {
                string assetPath = AssetDatabase.GetAssetPath(terrain.terrainData);
                if (string.IsNullOrEmpty(assetPath) || !copied.Add(assetPath)) continue;
                File.Copy(assetPath, Path.Combine(directory, Path.GetFileName(assetPath)), true);
            }
            Debug.Log("Road terrain backup saved to " + directory);
        }
    }
}
