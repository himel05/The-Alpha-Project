using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject.Editor
{
    public static class PaintSparseSpringForest
    {
        private const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
        private const int PatchCount = 8;
        private const int TreesPerPatch = 62;
        private const int EdgeTrunks = 300;
        private static readonly HashSet<int> ForestShapes = new HashSet<int>
        {
            1, 2, 3, 4, 5, 14, 15, 16, 17, 18, 19, 20, 21, 22,
            23, 24, 25, 26, 27, 28, 29, 30
        };

        private sealed class Tile
        {
            public Terrain terrain;
            public List<int> spring = new List<int>();
            public List<int> trunks = new List<int>();
            public List<TreeInstance> instances = new List<TreeInstance>();
        }

        [MenuItem("Alpha Project/Terrain/Paint Sparse Spring Forest")]
        public static void Paint()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before painting trees.");
            if (SceneManager.GetActiveScene().path != ScenePath)
                throw new InvalidOperationException("Open ExplorationBlockout before painting trees.");

            Terrain[] terrains = UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None);
            if (terrains.Length != 9)
                throw new InvalidOperationException("Expected nine terrain tiles; found " + terrains.Length);
            var tiles = new List<Tile>();
            var occupied = new List<Vector2>();
            int existingCount = 0;
            Bounds map = new Bounds(terrains[0].transform.position, Vector3.zero);
            foreach (Terrain terrain in terrains)
            {
                TerrainData data = terrain.terrainData;
                if (data == null)
                    throw new InvalidOperationException("Terrain data is missing: " + terrain.name);
                var tile = new Tile { terrain = terrain };
                TreeInstance[] existing = data.treeInstances;
                tile.instances.AddRange(existing);
                existingCount += existing.Length;
                foreach (TreeInstance instance in existing)
                    occupied.Add(new Vector2(terrain.transform.position.x + instance.position.x * data.size.x,
                        terrain.transform.position.z + instance.position.z * data.size.z));
                TreePrototype[] prototypes = data.treePrototypes;
                for (int i = 0; i < prototypes.Length; i++)
                {
                    GameObject prefab = prototypes[i].prefab;
                    if (prefab == null) continue;
                    Match spring = Regex.Match(prefab.name, @"^Tree_(\d+)_Spring_URP$");
                    if (spring.Success && ForestShapes.Contains(int.Parse(spring.Groups[1].Value)))
                        tile.spring.Add(i);
                    else if (Regex.IsMatch(prefab.name, @"^TreeTrunk_\d+_URP$"))
                        tile.trunks.Add(i);
                }
                if (tile.spring.Count != ForestShapes.Count || tile.trunks.Count != 56)
                    throw new InvalidOperationException("Paint Trees catalog is incomplete on " + terrain.name);
                tiles.Add(tile);
                map.Encapsulate(terrain.transform.position);
                map.Encapsulate(terrain.transform.position + data.size);
            }

            var report = new StringBuilder("kind,prototype,tile,x,z\n");
            var random = new System.Random(240926);
            var reserved = ReservedAreas();
            Physics.SyncTransforms();
            int forestCount = 0;
            for (int patch = 0; patch < PatchCount; patch++)
            {
                float angle = (patch + .13f) * Mathf.PI * 2f / PatchCount;
                float distance = 720f + (patch % 3) * 95f;
                Vector2 center = new Vector2(map.center.x + Mathf.Cos(angle) * distance,
                    map.center.z + Mathf.Sin(angle) * distance);
                int placed = 0;
                for (int attempt = 0; attempt < 2600 && placed < TreesPerPatch; attempt++)
                {
                    float a = (float)random.NextDouble() * Mathf.PI * 2f;
                    float r = Mathf.Sqrt((float)random.NextDouble());
                    Vector2 point = center + new Vector2(Mathf.Cos(a) * (215f + patch % 3 * 16f),
                        Mathf.Sin(a) * (245f - patch % 2 * 15f)) * r;
                    if (EdgeDistance(point, map) < 385f) continue;
                    if (Mathf.PerlinNoise(point.x * .0031f + 17f, point.y * .0031f + 41f) < .38f)
                        continue;
                    if (!TryPlace(tiles, map, reserved, occupied, random, point, false, report)) continue;
                    placed++;
                    forestCount++;
                }
            }

            int trunkCount = 0;
            for (int attempt = 0; attempt < 28000 && trunkCount < EdgeTrunks; attempt++)
            {
                float inset = Mathf.Lerp(55f, 315f, (float)random.NextDouble());
                float along = (float)random.NextDouble();
                int side = random.Next(4);
                Vector2 point = side == 0 ? new Vector2(map.min.x + inset,
                        Mathf.Lerp(map.min.z + 55f, map.max.z - 55f, along))
                    : side == 1 ? new Vector2(map.max.x - inset,
                        Mathf.Lerp(map.min.z + 55f, map.max.z - 55f, along))
                    : side == 2 ? new Vector2(Mathf.Lerp(map.min.x + 55f, map.max.x - 55f, along),
                        map.min.z + inset)
                    : new Vector2(Mathf.Lerp(map.min.x + 55f, map.max.x - 55f, along),
                        map.max.z - inset);
                if (!TryPlace(tiles, map, reserved, occupied, random, point, true, report)) continue;
                trunkCount++;
            }

            if (forestCount < 390 || trunkCount < 230)
                throw new InvalidOperationException("Placement too sparse: " + forestCount +
                    " spring trees, " + trunkCount + " trunks. Terrain data was not changed.");

            string backup = Backup(tiles);
            foreach (Tile tile in tiles)
            {
                TerrainData data = tile.terrain.terrainData;
                Undo.RegisterCompleteObjectUndo(data, "Paint sparse spring forest");
                data.SetTreeInstances(tile.instances.ToArray(), false);
                EditorUtility.SetDirty(data);
                tile.terrain.Flush();
            }
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory("Verification");
            File.WriteAllText("Verification/SparseForestPlacement.csv", report.ToString());
            Debug.Log("Paint Trees: preserved " + existingCount + " existing trees; added " +
                forestCount + " spring trees in " + PatchCount +
                " open forest patches and " + trunkCount + " trunks near the map edges. " +
                "Minimum spacing 28 m; backup: " + backup);
        }

        [MenuItem("Alpha Project/Terrain/Enrich Spring Forest")]
        public static void Enrich()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before painting trees.");
            if (SceneManager.GetActiveScene().path != ScenePath)
                throw new InvalidOperationException("Open ExplorationBlockout before painting trees.");
            if (File.Exists("Verification/SpringForestEnrichment.csv"))
                throw new InvalidOperationException("The spring forest has already been enriched.");

            Terrain[] terrains = UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None);
            if (terrains.Length != 9)
                throw new InvalidOperationException("Expected nine terrain tiles; found " + terrains.Length);
            var tiles = new List<Tile>();
            var occupied = new List<Vector2>();
            Bounds map = new Bounds(terrains[0].transform.position, Vector3.zero);
            int resized = 0;
            foreach (Terrain terrain in terrains)
            {
                TerrainData data = terrain.terrainData;
                var tile = new Tile { terrain = terrain };
                tile.instances.AddRange(data.treeInstances);
                TreePrototype[] prototypes = data.treePrototypes;
                for (int i = 0; i < prototypes.Length; i++)
                {
                    GameObject prefab = prototypes[i].prefab;
                    if (prefab == null) continue;
                    Match spring = Regex.Match(prefab.name, @"^Tree_(\d+)_Spring_URP$");
                    if (spring.Success && ForestShapes.Contains(int.Parse(spring.Groups[1].Value)))
                        tile.spring.Add(i);
                }
                if (tile.spring.Count != ForestShapes.Count)
                    throw new InvalidOperationException("Spring Paint Trees catalog is incomplete on " + terrain.name);
                for (int i = 0; i < tile.instances.Count; i++)
                {
                    TreeInstance instance = tile.instances[i];
                    occupied.Add(new Vector2(terrain.transform.position.x + instance.position.x * data.size.x,
                        terrain.transform.position.z + instance.position.z * data.size.z));
                    if (!tile.spring.Contains(instance.prototypeIndex)) continue;
                    GameObject prefab = prototypes[instance.prototypeIndex].prefab;
                    LODGroup lod = prefab.GetComponent<LODGroup>();
                    if (lod == null) continue;
                    float target = 6.8f + 1.4f * Mathf.PerlinNoise(instance.position.x * 13f,
                        instance.position.z * 13f);
                    float scale = Mathf.Clamp(target / Mathf.Max(1f, lod.size), 1f, 2.8f);
                    if (instance.heightScale >= scale) continue;
                    float ratio = scale / instance.heightScale;
                    instance.heightScale = scale;
                    instance.widthScale *= ratio;
                    tile.instances[i] = instance;
                    resized++;
                }
                tiles.Add(tile);
                map.Encapsulate(terrain.transform.position);
                map.Encapsulate(terrain.transform.position + data.size);
            }

            var random = new System.Random(240927);
            var reserved = ReservedAreas();
            var report = new StringBuilder("kind,prototype,tile,x,z\n");
            Physics.SyncTransforms();
            int added = 0;
            for (int patch = 0; patch < PatchCount; patch++)
            {
                float angle = (patch + .13f) * Mathf.PI * 2f / PatchCount;
                float distance = 720f + (patch % 3) * 95f;
                Vector2 center = new Vector2(map.center.x + Mathf.Cos(angle) * distance,
                    map.center.z + Mathf.Sin(angle) * distance);
                int placed = 0;
                for (int attempt = 0; attempt < 3800 && placed < 45; attempt++)
                {
                    float a = (float)random.NextDouble() * Mathf.PI * 2f;
                    float r = Mathf.Sqrt((float)random.NextDouble());
                    Vector2 point = center + new Vector2(Mathf.Cos(a) * (215f + patch % 3 * 16f),
                        Mathf.Sin(a) * (245f - patch % 2 * 15f)) * r;
                    if (EdgeDistance(point, map) < 385f) continue;
                    if (Mathf.PerlinNoise(point.x * .0031f + 17f, point.y * .0031f + 41f) < .38f)
                        continue;
                    if (!TryPlace(tiles, map, reserved, occupied, random, point, false, report,
                            22f, true)) continue;
                    placed++;
                    added++;
                }
            }
            if (added < 250)
                throw new InvalidOperationException("Could only place " + added +
                    " more spring trees. Terrain data was not changed.");

            string backup = Backup(tiles);
            foreach (Tile tile in tiles)
            {
                TerrainData data = tile.terrain.terrainData;
                Undo.RegisterCompleteObjectUndo(data, "Enrich spring forest");
                data.SetTreeInstances(tile.instances.ToArray(), false);
                EditorUtility.SetDirty(data);
                tile.terrain.Flush();
            }
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory("Verification");
            File.WriteAllText("Verification/SpringForestEnrichment.csv", report.ToString());
            Debug.Log("Paint Trees: enlarged " + resized + " spring trees and added " + added +
                " more with 22 m minimum spacing. Backup: " + backup);
        }

        [MenuItem("Alpha Project/Terrain/Audit Painted Trees")]
        public static void Audit()
        {
            if (SceneManager.GetActiveScene().path != ScenePath)
                throw new InvalidOperationException("Open ExplorationBlockout before auditing trees.");
            var counts = new StringBuilder("tile,prototype,count\n");
            var positions = new StringBuilder("tile,prototype,x,z\n");
            int total = 0;
            foreach (Terrain terrain in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                TerrainData data = terrain.terrainData;
                string tile = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(data));
                var perPrototype = new int[data.treePrototypes.Length];
                foreach (TreeInstance instance in data.treeInstances)
                {
                    if (instance.prototypeIndex < 0 || instance.prototypeIndex >= perPrototype.Length)
                        throw new InvalidOperationException("Invalid tree prototype index on " + tile);
                    perPrototype[instance.prototypeIndex]++;
                    GameObject prefab = data.treePrototypes[instance.prototypeIndex].prefab;
                    positions.Append(tile).Append(',').Append(prefab != null ? prefab.name : "MISSING")
                        .Append(',').Append((terrain.transform.position.x + instance.position.x * data.size.x)
                            .ToString("F2", CultureInfo.InvariantCulture))
                        .Append(',').Append((terrain.transform.position.z + instance.position.z * data.size.z)
                            .ToString("F2", CultureInfo.InvariantCulture)).Append('\n');
                    total++;
                }
                for (int i = 0; i < perPrototype.Length; i++)
                {
                    if (perPrototype[i] == 0) continue;
                    GameObject prefab = data.treePrototypes[i].prefab;
                    counts.Append(tile).Append(',').Append(prefab != null ? prefab.name : "MISSING")
                        .Append(',').Append(perPrototype[i]).Append('\n');
                }
            }
            Directory.CreateDirectory("Verification");
            File.WriteAllText("Verification/PaintedTreesAudit.csv", counts.ToString());
            File.WriteAllText("Verification/PaintedTreePositions.csv", positions.ToString());
            Debug.Log("Paint Trees audit: " + total + " instances across nine tiles. " +
                "Verification/PaintedTreesAudit.csv");
        }

        [MenuItem("Alpha Project/Terrain/View Spring Forest")]
        public static void ViewSpringForest()
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null) throw new InvalidOperationException("Open a Scene view first.");
            Vector3 point = new Vector3(1120f, 0f, 720f);
            foreach (Terrain terrain in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                Vector3 origin = terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                if (point.x < origin.x || point.x > origin.x + size.x ||
                    point.z < origin.z || point.z > origin.z + size.z) continue;
                point.y = terrain.SampleHeight(point) + origin.y + 15f;
                break;
            }
            view.LookAt(point, Quaternion.Euler(48f, 20f, 0f), 95f);
            view.Repaint();
        }

        private static bool TryPlace(List<Tile> tiles, Bounds map, List<Bounds> reserved,
            List<Vector2> occupied, System.Random random, Vector2 point, bool trunk,
            StringBuilder report, float spacingOverride = 0f, bool normalizeTreeHeight = false)
        {
            if (EdgeDistance(point, map) < 48f) return false;
            float spacing = spacingOverride > 0f ? spacingOverride : trunk ? 34f : 28f;
            float spacingSquared = spacing * spacing;
            foreach (Vector2 other in occupied)
                if ((point - other).sqrMagnitude < spacingSquared) return false;
            foreach (Bounds area in reserved)
                if (point.x >= area.min.x && point.x <= area.max.x &&
                    point.y >= area.min.z && point.y <= area.max.z) return false;

            foreach (Tile tile in tiles)
            {
                Terrain terrain = tile.terrain;
                TerrainData data = terrain.terrainData;
                Vector3 origin = terrain.transform.position;
                float u = (point.x - origin.x) / data.size.x;
                float v = (point.y - origin.z) / data.size.z;
                if (u <= .002f || v <= .002f || u >= .998f || v >= .998f) continue;
                if (data.GetSteepness(u, v) > (trunk ? 31f : 23f)) return false;
                float y = terrain.SampleHeight(new Vector3(point.x, 0f, point.y)) + origin.y;
                if (NearStructure(new Vector3(point.x, y, point.y), trunk ? 9f : 15f)) return false;
                List<int> indices = trunk ? tile.trunks : tile.spring;
                int index = indices[random.Next(indices.Count)];
                float size = trunk ? Mathf.Lerp(.9f, 1.3f, (float)random.NextDouble())
                    : Mathf.Lerp(.88f, 1.22f, (float)random.NextDouble());
                if (normalizeTreeHeight)
                {
                    LODGroup lod = data.treePrototypes[index].prefab.GetComponent<LODGroup>();
                    if (lod != null)
                        size = Mathf.Clamp((6.8f + 1.4f * (float)random.NextDouble()) /
                            Mathf.Max(1f, lod.size), 1f, 2.8f);
                }
                tile.instances.Add(new TreeInstance
                {
                    position = new Vector3(u, data.GetInterpolatedHeight(u, v) / data.size.y, v),
                    prototypeIndex = index,
                    widthScale = size * Mathf.Lerp(.93f, 1.07f, (float)random.NextDouble()),
                    heightScale = size,
                    rotation = (float)random.NextDouble() * Mathf.PI * 2f,
                    color = Color.white,
                    lightmapColor = Color.white
                });
                occupied.Add(point);
                report.Append(trunk ? "trunk" : "spring").Append(',')
                    .Append(data.treePrototypes[index].prefab.name).Append(',')
                    .Append(Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(data))).Append(',')
                    .Append(point.x.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                    .Append(point.y.ToString("F2", CultureInfo.InvariantCulture)).Append('\n');
                return true;
            }
            return false;
        }

        private static float EdgeDistance(Vector2 point, Bounds map)
        {
            return Mathf.Min(point.x - map.min.x, map.max.x - point.x,
                point.y - map.min.z, map.max.z - point.y);
        }

        private static List<Bounds> ReservedAreas()
        {
            var areas = new List<Bounds>();
            string[] names = { "exploration area", "out side house area",
                "gunner settlement area", "main settlement area" };
            foreach (string name in names)
            {
                GameObject target = GameObject.Find(name);
                Renderer renderer = target != null ? target.GetComponent<Renderer>() : null;
                if (renderer == null) continue;
                Bounds bounds = renderer.bounds;
                bounds.Expand(new Vector3(55f, 0f, 55f));
                areas.Add(bounds);
            }
            return areas;
        }

        private static bool NearStructure(Vector3 world, float radius)
        {
            Collider[] hits = Physics.OverlapSphere(world + Vector3.up * 2f, radius,
                ~0, QueryTriggerInteraction.Ignore);
            foreach (Collider hit in hits)
            {
                if (hit is TerrainCollider) continue;
                string name = hit.gameObject.name.ToLowerInvariant();
                if (name == "map" || name == "ground" || name == "terrain" ||
                    name.Contains("mountain") || name.Contains("landform")) continue;
                return true;
            }
            return false;
        }

        private static string Backup(List<Tile> tiles)
        {
            AssetDatabase.SaveAssets();
            string folder = "Backups/SparseForest-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(folder);
            foreach (Tile tile in tiles)
            {
                string path = AssetDatabase.GetAssetPath(tile.terrain.terrainData);
                File.Copy(path, folder + "/" + Path.GetFileName(path));
            }
            return folder;
        }
    }
}
