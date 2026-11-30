using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace AlphaProject.Editor
{
    // Denser forest in the eight spring-forest patches, three small survivor camps
    // (Polygon-Lite Survival Collection) in clearings inside the forest, and a narrow dirt
    // trail from the nearest road to each camp.
    //
    // Trees are ordinary terrain tree instances, so TerrainTreeColliderBootstrap gives them
    // trunk colliders at runtime (bushes stay walk-through). Before anything changes the scene
    // and the nine terrain data assets are copied to Backups/ForestCamps_<time>/;
    // "Revert" restores trees, ground paint and grass from that copy and removes the camps.
    //
    // Remote trigger: write a command per line to Temp/ForestCamps.job
    // (all, revert, view 1|2|3, capture). Reports go to Tools/ForestCamps/.
    public static class ForestCamps
    {
        private const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
        private const string Request = "Temp/ForestCamps.job";
        private const string ReportFolder = "Tools/ForestCamps";
        private const string AssetFolder = "Assets/Environment/ForestCamps";
        private const string RootName = "12 Forest Camps";
        private const string PackRoot = "Assets/Polygon-Lite Survival Collection/Prefabs/";
        private const string PackMaterialPath =
            "Assets/PrototypeMaterials/ImportedURP/e47e8f0bb92aaff4c93eedb0398a1c96_2100000.mat";
        private const string BushFolder = "Assets/Environment/WastelandVillage/Trees/";
        private const string FirePrefabPath = "Assets/Polygonal Particles/Assets/Prefabs/Fire/Fire03_Mobile.prefab";
        private static readonly string[] Commands = { "all", "revert", "view", "capture", "redo2", "redo3", "redo4", "redo5", "redo6", "redo7", "redo8" };

        // ---- Tunable values (chosen by eye, not from a spec) ----
        private const int PatchCount = 8;              // same patches as PaintSparseSpringForest
        private const float PatchGrow = 1.12f;         // forest reaches a little past the old patch edge
        private const float TreeSpacing = 8.5f;        // min distance between trees in the forest core
        private const float EdgeSpacing = 12f;         // ... at the forest edge (thins out)
        private const float DeadTreeShare = .15f;      // leafless trunks mixed in (wasteland look)
        private const float BushSpacing = 5f;
        private const float ClearingRadius = 14f;      // trees removed around each camp
        private const float TrailHalfWidth = 1.8f;     // painted trail core (3.6 m wide)
        private const float TrailFalloff = 1.8f;
        private const float TrailTreeClearance = 9f;   // no tree within this distance of the trail centre (user: keep the trail sides open)
        private const float TrailBushClearance = 6f;
        private const float RoadClearance = 6f;        // extra gap between new trees and road edges
        private const float BuildingClearance = 10f;   // no tree within this distance of a building (user request)
        private const float BuildingBushClearance = 4f;
        private const float TreeHeightMultiplier = 2f;  // user: trees about twice as tall
        private const float TreeWidthMultiplier = 1.4f; // keep trunks/crowns from looking stretched

        // Small camp props that get a Rigidbody so they fall, roll and can be knocked over (user request).
        private static readonly HashSet<string> LooseProps = new HashSet<string>
        {
            "Canned_food_A_01", "Canned_food_B_01", "Flask", "Pan", "Meat_01", "SM_Camping_Axe", "SM_Hammer",
            "SM_Fishing_Rod", "SM_THE_CLOTH", "SM_Chainsaw", "SM_Canister_01", "SM_Woods_02",
            "SM_GAS_CYLINDER_01", "SM_GAS_CYLINDER_02"
        };

        private sealed class Tile
        {
            public Terrain terrain;
            public TerrainData data;
            public Vector3 origin, size;
            public List<TreeInstance> instances;
            public List<int> leafy = new List<int>(), dead = new List<int>(), bushes = new List<int>();
        }

        private sealed class Patch
        {
            public int index;
            public Vector2 center, radius;
            public int existing;
        }

        private sealed class Camp
        {
            public int number;
            public string name;
            public Patch patch;
            public Vector2 center, toTrail;
            public List<Vector2> trail = new List<Vector2>();
            public float trailLength, maxGrade, roadDistance;
        }

        private sealed class Grid
        {
            private readonly float cell;
            private readonly Dictionary<long, List<Vector2>> cells = new Dictionary<long, List<Vector2>>();
            public Grid(float cell) { this.cell = cell; }
            private long Key(int x, int z) { return ((long)x << 32) ^ (uint)z; }
            public void Add(Vector2 p)
            {
                long k = Key(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell));
                if (!cells.TryGetValue(k, out List<Vector2> list)) cells[k] = list = new List<Vector2>();
                list.Add(p);
            }
            public float Nearest(Vector2 p, float max)
            {
                int r = Mathf.CeilToInt(max / cell);
                int cx = Mathf.FloorToInt(p.x / cell), cz = Mathf.FloorToInt(p.y / cell);
                float best = max * max;
                for (int x = cx - r; x <= cx + r; x++)
                for (int z = cz - r; z <= cz + r; z++)
                {
                    if (!cells.TryGetValue(Key(x, z), out List<Vector2> list)) continue;
                    foreach (Vector2 q in list) best = Mathf.Min(best, (q - p).sqrMagnitude);
                }
                return Mathf.Sqrt(best);
            }
        }

        // ------------------------------------------------------------------ remote trigger

        [InitializeOnLoadMethod]
        private static void Initialize() { EditorApplication.update += ProcessRequest; }

        private static void ProcessRequest()
        {
            if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode) return;
            string[] lines;
            try
            {
                lines = File.ReadAllLines(Request).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                if (lines.Any(c => Array.IndexOf(Commands, c.Split(' ')[0]) < 0)) return;
                File.Delete(Request);
            }
            catch (IOException) { return; }
            Directory.CreateDirectory(ReportFolder);
            foreach (string command in lines)
            {
                try
                {
                    File.WriteAllText(ReportFolder + "/last-command.txt", command + " started " + DateTime.Now.ToString("s"));
                    string[] parts = command.Split(' ');
                    if (parts[0] == "all") Apply();
                    else if (parts[0] == "revert") Revert();
                    else if (parts[0] == "view") View(parts.Length > 1 ? int.Parse(parts[1]) : 1);
                    else if (parts[0] == "capture") Capture();
                    else if (parts[0] == "redo2" || parts[0] == "redo3" || parts[0] == "redo4" || parts[0] == "redo5" || parts[0] == "redo6" || parts[0] == "redo7" || parts[0] == "redo8") { Revert(); Apply(); Capture(); }
                    File.AppendAllText(ReportFolder + "/last-command.txt", "\nfinished " + DateTime.Now.ToString("s"));
                }
                catch (Exception e)
                {
                    File.WriteAllText(ReportFolder + "/error.txt", DateTime.Now.ToString("s") + " " + command + "\n" + e);
                    Debug.LogException(e);
                }
            }
        }

        // ------------------------------------------------------------------ menu

        [MenuItem("Alpha Project/Environment/Forest Camps/1 Densify Forest + Build 3 Camps + Trails")]
        public static void Apply()
        {
            Scene scene = RequireScene();
            if (GameObject.Find(RootName) != null)
                throw new InvalidOperationException(RootName + " already exists. Run Revert first.");
            string backup = BackupAll(scene);
            var originalPrototypes = Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None)
                .ToDictionary(t => t.terrainData, t => t.terrainData.treePrototypes);
            try { ApplyInner(scene, backup); }
            catch
            {
                // nothing is saved before the final step; put back any bush prototypes that were added in memory
                foreach (var pair in originalPrototypes) { pair.Key.treePrototypes = pair.Value; pair.Key.RefreshPrototypes(); }
                throw;
            }
        }

        private static void ApplyInner(Scene scene, string backup)
        {
            List<Tile> tiles = LoadTiles();
            Bounds map = MapBounds(tiles);
            List<Bounds> reserved = ReservedAreas();
            List<Vector3> roads = RoadSamples(); // x, z, half width
            var roadGrid = new Grid(20f);
            float maxRoadHalf = 0f;
            foreach (Vector3 r in roads) { roadGrid.Add(new Vector2(r.x, r.y)); maxRoadHalf = Mathf.Max(maxRoadHalf, r.z); }
            Physics.SyncTransforms();

            var report = new StringBuilder("Forest camps\n");
            var random = new Random(291126);
            List<Patch> patches = Patches(map, tiles);
            foreach (Patch p in patches)
                report.AppendLine("Patch " + p.index + " centre " + F(p.center) + " radius " + F(p.radius) + " existing trees " + p.existing);

            // 1. camp sites and trails first, so the new forest leaves room for them.
            List<Camp> camps = ChooseCamps(patches, tiles, map, reserved, roadGrid, roads, random);
            if (camps.Count < 3) throw new InvalidOperationException("Only found " + camps.Count + " camp sites. Nothing changed.");
            var trailGrid = new Grid(6f);
            foreach (Camp camp in camps) foreach (Vector2 p in camp.trail) trailGrid.Add(p);

            report.AppendLine("Backup: " + backup);

            List<Bounds> buildings = Buildings();
            report.AppendLine("Buildings kept clear of trees: " + buildings.Count + " colliders");

            // 2. clear existing trees out of clearings, trail corridors and building surroundings.
            int removed = 0, removedNearBuildings = 0;
            foreach (Tile tile in tiles)
            {
                int before = tile.instances.Count;
                tile.instances.RemoveAll(t =>
                {
                    Vector2 w = World(tile, t.position);
                    if (camps.Any(c => (w - c.center).sqrMagnitude < ClearingRadius * ClearingRadius)) return true;
                    if (trailGrid.Nearest(w, TrailTreeClearance) < TrailTreeClearance) return true;
                    float clear = tile.bushes.Contains(t.prototypeIndex) ? BuildingBushClearance : BuildingClearance;
                    if (NearBuilding(buildings, w, clear)) { removedNearBuildings++; return true; }
                    return false;
                });
                removed += before - tile.instances.Count;
            }

            // 3. densify the forest patches (trees, then undergrowth bushes).
            var trees = new Grid(12f);
            var bushes = new Grid(8f);
            foreach (Tile tile in tiles)
                foreach (TreeInstance t in tile.instances)
                    (tile.bushes.Contains(t.prototypeIndex) ? bushes : trees).Add(World(tile, t.position));
            int addedTrees = 0, addedBushes = 0, addedDead = 0;
            foreach (Patch patch in patches)
            {
                Vector2 half = patch.radius * PatchGrow;
                for (float x = patch.center.x - half.x; x <= patch.center.x + half.x; x += 5f)
                for (float z = patch.center.y - half.y; z <= patch.center.y + half.y; z += 5f)
                {
                    Vector2 p = new Vector2(x + (float)(random.NextDouble() - .5) * 4.6f, z + (float)(random.NextDouble() - .5) * 4.6f);
                    float f = ForestFactor(patch, p);
                    if (f <= .02f || random.NextDouble() > f * .95f) continue;
                    float spacing = Mathf.Lerp(EdgeSpacing, TreeSpacing, f);
                    if (trees.Nearest(p, spacing) < spacing) continue;
                    if (!FreeGround(p, map, reserved, roadGrid, roads, camps, trailGrid, ClearingRadius + 2f, TrailTreeClearance + .5f)) continue;
                    Tile tile = TileAt(tiles, p);
                    if (tile == null || Steepness(tile, p) > 28f || NearBuilding(buildings, p, BuildingClearance) || NearStructure(tile, p, 6f)) continue;
                    bool dead = random.NextDouble() < DeadTreeShare || tile.leafy.Count == 0;
                    List<int> pool = dead && tile.dead.Count > 0 ? tile.dead : tile.leafy;
                    if (pool.Count == 0) continue;
                    AddTree(tile, p, pool[random.Next(pool.Count)], random, true);
                    trees.Add(p);
                    addedTrees++;
                    if (dead) addedDead++;
                }
                for (float x = patch.center.x - half.x; x <= patch.center.x + half.x; x += 4f)
                for (float z = patch.center.y - half.y; z <= patch.center.y + half.y; z += 4f)
                {
                    Vector2 p = new Vector2(x + (float)(random.NextDouble() - .5) * 3.6f, z + (float)(random.NextDouble() - .5) * 3.6f);
                    float f = ForestFactor(patch, p);
                    if (f <= .02f) continue;
                    // more undergrowth along the forest edge than deep inside
                    float chance = f * .12f + (f > .1f && f < .65f ? .12f : 0f);
                    if (random.NextDouble() > chance) continue;
                    if (bushes.Nearest(p, BushSpacing) < BushSpacing || trees.Nearest(p, 2.2f) < 2.2f) continue;
                    if (!FreeGround(p, map, reserved, roadGrid, roads, camps, trailGrid, ClearingRadius - 1f, TrailBushClearance)) continue;
                    Tile tile = TileAt(tiles, p);
                    if (tile == null || tile.bushes.Count == 0 || Steepness(tile, p) > 32f || NearBuilding(buildings, p, BuildingBushClearance) || NearStructure(tile, p, 3f)) continue;
                    AddTree(tile, p, tile.bushes[random.Next(tile.bushes.Count)], random, false);
                    bushes.Add(p);
                    addedBushes++;
                }
            }
            if (addedTrees < 1500)
                throw new InvalidOperationException("Only " + addedTrees + " trees fit; nothing was saved. Backup untouched: " + backup);

            // every tree on the map (not bushes) twice as tall; colliders follow heightScale at runtime
            int scaled = 0;
            foreach (Tile tile in tiles)
                for (int i = 0; i < tile.instances.Count; i++)
                {
                    TreeInstance t = tile.instances[i];
                    if (tile.bushes.Contains(t.prototypeIndex)) continue;
                    t.heightScale *= TreeHeightMultiplier;
                    t.widthScale *= TreeWidthMultiplier;
                    tile.instances[i] = t;
                    scaled++;
                }
            report.AppendLine("Trees scaled x" + TreeHeightMultiplier + " height, x" + TreeWidthMultiplier + " width: " + scaled);

            foreach (Tile tile in tiles)
            {
                Undo.RegisterCompleteObjectUndo(tile.data, "Forest camps");
                tile.data.SetTreeInstances(tile.instances.ToArray(), false);
                tile.terrain.Flush();
            }

            // 4. ground paint + grass clearing for camps and trails.
            foreach (Tile tile in tiles) report.Append(PaintGround(tile, camps, trailGrid, random));

            // 5. camp objects.
            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Forest camps");
            Material packMaterial = AssetDatabase.LoadAssetAtPath<Material>(PackMaterialPath);
            if (packMaterial == null) throw new InvalidOperationException("Survival URP material missing: " + PackMaterialPath);
            GameObject fire = PrepareFire();
            float scale = PackScale(packMaterial);
            var missing = new HashSet<string>();
            foreach (Camp camp in camps) BuildCamp(root.transform, camp, tiles, packMaterial, fire, scale, random, missing);

            foreach (Tile tile in tiles) EditorUtility.SetDirty(tile.data);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene.");

            report.AppendLine("Removed trees in clearings/trails/near buildings: " + removed + " (near buildings " + removedNearBuildings + ")");
            report.AppendLine("Added trees: " + addedTrees + " (dead trunks " + addedDead + "), bushes: " + addedBushes);
            report.AppendLine("Pack scale: " + scale.ToString("0.00", CultureInfo.InvariantCulture));
            if (missing.Count > 0) report.AppendLine("Missing prefabs: " + string.Join(", ", missing));
            foreach (Camp c in camps)
                report.AppendLine("Camp " + c.number + " '" + c.name + "' patch " + c.patch.index + " at " + F(c.center) +
                    " ground " + Ground(tiles, c.center).ToString("0.0", CultureInfo.InvariantCulture) +
                    "; trail " + c.trailLength.ToString("0", CultureInfo.InvariantCulture) + " m, max grade " +
                    (c.maxGrade * 100f).ToString("0", CultureInfo.InvariantCulture) + "%, road was " +
                    c.roadDistance.ToString("0", CultureInfo.InvariantCulture) + " m away");
            int total = tiles.Sum(t => t.instances.Count);
            report.AppendLine("Tree instances now: " + total);
            Directory.CreateDirectory(ReportFolder);
            File.WriteAllText(ReportFolder + "/apply.txt", report.ToString());
            File.WriteAllText(ReportFolder + "/backup.txt", backup);
            Debug.Log("[ForestCamps] " + report.ToString().Replace("\n", " | "));
            View(1);
        }

        [MenuItem("Alpha Project/Environment/Forest Camps/2 Revert (restore terrain backup, remove camps)")]
        public static void Revert()
        {
            Scene scene = RequireScene();
            string backupFile = ReportFolder + "/backup.txt";
            if (!File.Exists(backupFile)) throw new InvalidOperationException("No forest camps backup recorded.");
            string backup = File.ReadAllText(backupFile).Trim();
            string temp = AssetFolder + "/_Restore";
            Directory.CreateDirectory(temp);
            int restored = 0;
            foreach (Terrain terrain in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                TerrainData data = terrain.terrainData;
                string path = AssetDatabase.GetAssetPath(data);
                string source = backup + "/" + Path.GetFileName(path);
                if (!File.Exists(source)) continue;
                string copy = temp + "/" + Path.GetFileName(path);
                File.Copy(source, copy, true);
                AssetDatabase.ImportAsset(copy, ImportAssetOptions.ForceSynchronousImport);
                TerrainData old = AssetDatabase.LoadAssetAtPath<TerrainData>(copy);
                if (old == null) continue;
                Undo.RegisterCompleteObjectUndo(data, "Revert forest camps");
                data.treePrototypes = old.treePrototypes;
                data.RefreshPrototypes();
                data.SetTreeInstances(old.treeInstances, false);
                if (old.alphamapResolution == data.alphamapResolution && old.alphamapLayers == data.alphamapLayers)
                    data.SetAlphamaps(0, 0, old.GetAlphamaps(0, 0, old.alphamapWidth, old.alphamapHeight));
                if (old.detailResolution == data.detailResolution && old.detailPrototypes.Length == data.detailPrototypes.Length)
                    for (int l = 0; l < data.detailPrototypes.Length; l++)
                        data.SetDetailLayer(0, 0, l, old.GetDetailLayer(0, 0, old.detailWidth, old.detailHeight, l));
                EditorUtility.SetDirty(data);
                terrain.Flush();
                restored++;
            }
            AssetDatabase.DeleteAsset(temp);
            GameObject root = GameObject.Find(RootName);
            if (root != null) Undo.DestroyObjectImmediate(root);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Directory.CreateDirectory(ReportFolder);
            File.WriteAllText(ReportFolder + "/revert.txt", "Restored " + restored + " terrain tiles from " + backup + "\n");
        }

        [MenuItem("Alpha Project/Environment/Forest Camps/View Camp 1")] private static void View1() { View(1); }
        [MenuItem("Alpha Project/Environment/Forest Camps/View Camp 2")] private static void View2() { View(2); }
        [MenuItem("Alpha Project/Environment/Forest Camps/View Camp 3")] private static void View3() { View(3); }

        public static void View(int number)
        {
            Transform camp = FindCamp(number);
            if (camp == null || SceneView.lastActiveSceneView == null) return;
            Selection.activeGameObject = camp.gameObject;
            SceneView.lastActiveSceneView.LookAt(camp.position + Vector3.up * 1.5f, Quaternion.Euler(38f, camp.eulerAngles.y + 180f, 0f), 26f);
            SceneView.RepaintAll();
        }

        [MenuItem("Alpha Project/Environment/Forest Camps/Capture Previews")]
        public static void Capture()
        {
            Directory.CreateDirectory(ReportFolder);
            for (int n = 1; n <= 3; n++)
            {
                Transform camp = FindCamp(n);
                if (camp == null) continue;
                Vector3 c = camp.position;
                Vector3 back = -camp.forward;
                Shot(c + camp.forward * 12f + Vector3.up * 4f, c + Vector3.up * .8f, 55f, ReportFolder + "/camp-" + n + ".png");
                Shot(c + Vector3.up * 120f + back * 40f, c, 50f, ReportFolder + "/camp-" + n + "-above.png");
                Transform trail = camp.Find("Trail Head");
                if (trail != null)
                    Shot(trail.position + Vector3.up * 2.2f - trail.forward * 4f, trail.position + trail.forward * 20f + Vector3.up * 1f, 65f,
                        ReportFolder + "/camp-" + n + "-trail.png");
            }
        }

        // ------------------------------------------------------------------ setup helpers

        private static Scene RequireScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open ExplorationBlockout in edit mode first.");
            return scene;
        }

        private static List<Tile> LoadTiles()
        {
            var tiles = new List<Tile>();
            GameObject[] bushPrefabs = new[] { "Bush_01_URP_Weathered", "Bush_05_URP_Weathered", "Bush_09_URP_Weathered" }
                .Select(n => AssetDatabase.LoadAssetAtPath<GameObject>(BushFolder + n + ".prefab")).Where(p => p != null).ToArray();
            foreach (Terrain terrain in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                TerrainData data = terrain.terrainData;
                if (data == null) continue;
                var tile = new Tile { terrain = terrain, data = data, origin = terrain.transform.position, size = data.size,
                    instances = data.treeInstances.ToList() };
                TreePrototype[] prototypes = data.treePrototypes;
                Classify(tile, prototypes);
                if (tile.bushes.Count == 0 && bushPrefabs.Length > 0)
                {
                    var list = prototypes.ToList();
                    foreach (GameObject b in bushPrefabs) list.Add(new TreePrototype { prefab = b, bendFactor = 0f });
                    data.treePrototypes = list.ToArray();
                    data.RefreshPrototypes();
                    tile.leafy.Clear(); tile.dead.Clear(); tile.bushes.Clear();
                    Classify(tile, data.treePrototypes);
                }
                tiles.Add(tile);
            }
            if (tiles.Count == 0) throw new InvalidOperationException("No terrains in the scene.");
            return tiles;
        }

        private static void Classify(Tile tile, TreePrototype[] prototypes)
        {
            for (int i = 0; i < prototypes.Length; i++)
            {
                GameObject prefab = prototypes[i].prefab;
                if (prefab == null) continue;
                string n = prefab.name;
                if (n.IndexOf("bush", StringComparison.OrdinalIgnoreCase) >= 0) { tile.bushes.Add(i); continue; }
                if (n.StartsWith("TreeTrunk_")) { tile.dead.Add(i); continue; }
                Match m = Regex.Match(n, @"^Tree_(\d+)_");
                if (!m.Success) continue;
                // WastelandVillageApply swapped every third tree shape for a bare trunk in the _Weathered variants.
                bool bare = n.EndsWith("_Weathered") && int.Parse(m.Groups[1].Value) % 3 == 0;
                (bare ? tile.dead : tile.leafy).Add(i);
            }
        }

        private static Bounds MapBounds(List<Tile> tiles)
        {
            var map = new Bounds(tiles[0].origin, Vector3.zero);
            foreach (Tile t in tiles) { map.Encapsulate(t.origin); map.Encapsulate(t.origin + t.size); }
            return map;
        }

        private static List<Patch> Patches(Bounds map, List<Tile> tiles)
        {
            var list = new List<Patch>();
            for (int i = 0; i < PatchCount; i++)
            {
                float angle = (i + .13f) * Mathf.PI * 2f / PatchCount;
                float distance = 720f + (i % 3) * 95f;
                var p = new Patch
                {
                    index = i,
                    center = new Vector2(map.center.x + Mathf.Cos(angle) * distance, map.center.z + Mathf.Sin(angle) * distance),
                    radius = new Vector2(215f + i % 3 * 16f, 245f - i % 2 * 15f)
                };
                foreach (Tile t in tiles)
                    foreach (TreeInstance inst in t.instances)
                    {
                        if (!t.leafy.Contains(inst.prototypeIndex) && !IsTreeShape(t, inst.prototypeIndex)) continue;
                        Vector2 w = World(t, inst.position) - p.center;
                        if ((w.x * w.x) / (p.radius.x * p.radius.x) + (w.y * w.y) / (p.radius.y * p.radius.y) < 1f) p.existing++;
                    }
                list.Add(p);
            }
            return list;
        }

        private static bool IsTreeShape(Tile t, int index)
        {
            GameObject prefab = t.data.treePrototypes[index].prefab;
            return prefab != null && prefab.name.StartsWith("Tree_");
        }

        // 1 deep inside a patch, fading to 0 just past the old patch edge; same noise as the original painter.
        private static float ForestFactor(Patch patch, Vector2 p)
        {
            Vector2 d = p - patch.center;
            float r = Mathf.Sqrt((d.x * d.x) / (patch.radius.x * patch.radius.x) + (d.y * d.y) / (patch.radius.y * patch.radius.y));
            float wobble = (Mathf.PerlinNoise(p.x * .012f + 5f, p.y * .012f + 9f) - .5f) * .22f;
            float shape = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.68f, PatchGrow, r + wobble));
            float noise = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.28f, .46f,
                Mathf.PerlinNoise(p.x * .0031f + 17f, p.y * .0031f + 41f)));
            return Mathf.Clamp01(shape * Mathf.Lerp(.35f, 1f, noise));
        }

        private static List<Bounds> ReservedAreas()
        {
            var areas = new List<Bounds>();
            foreach (string name in new[] { "exploration area", "out side house area", "gunner settlement area", "main settlement area" })
            {
                GameObject target = GameObject.Find(name);
                Renderer renderer = target != null ? target.GetComponent<Renderer>() : null;
                if (renderer == null) continue;
                Bounds b = renderer.bounds;
                b.Expand(new Vector3(110f, 0f, 110f));
                areas.Add(b);
            }
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r.name != "area" && !r.name.EndsWith(" area")) continue;
                Bounds b = r.bounds;
                b.Expand(new Vector3(40f, 0f, 40f));
                areas.Add(b);
            }
            return areas;
        }

        private static List<Vector3> RoadSamples()
        {
            var result = new List<Vector3>();
            SplineRoadNetwork network = Object.FindObjectsByType<SplineRoadNetwork>(FindObjectsSortMode.None).FirstOrDefault();
            if (network == null) return result;
            SplineContainer container = network.GetComponent<SplineContainer>();
            if (container == null) return result;
            SerializedProperty widths = new SerializedObject(network).FindProperty("splineWidths");
            for (int s = 0; s < container.Splines.Count; s++)
            {
                float width = widths != null && s < widths.arraySize && widths.GetArrayElementAtIndex(s).floatValue >= .1f
                    ? widths.GetArrayElementAtIndex(s).floatValue : 9f;
                float length = container.CalculateLength(s);
                int count = Mathf.Max(2, Mathf.CeilToInt(length / 4f));
                for (int i = 0; i <= count; i++)
                {
                    Vector3 p = container.transform.TransformPoint((Vector3)container.Splines[s].EvaluatePosition(i / (float)count));
                    result.Add(new Vector3(p.x, p.z, width * .5f));
                }
            }
            return result;
        }

        private static bool FreeGround(Vector2 p, Bounds map, List<Bounds> reserved, Grid roadGrid, List<Vector3> roads,
            List<Camp> camps, Grid trailGrid, float campRadius, float trailRadius)
        {
            if (EdgeDistance(p, map) < 48f) return false;
            foreach (Bounds a in reserved)
                if (p.x >= a.min.x && p.x <= a.max.x && p.y >= a.min.z && p.y <= a.max.z) return false;
            foreach (Camp c in camps)
                if ((p - c.center).sqrMagnitude < campRadius * campRadius) return false;
            if (trailGrid.Nearest(p, trailRadius) < trailRadius) return false;
            // roads: half widths are 3-8 m; the coarse grid check first, then the exact one.
            if (roadGrid.Nearest(p, 20f) < 20f)
                foreach (Vector3 r in roads)
                {
                    float dx = r.x - p.x, dz = r.y - p.y;
                    float min = r.z + RoadClearance + 2f;
                    if (dx * dx + dz * dz < min * min) return false;
                }
            return true;
        }

        // Tall solid things with a house-sized footprint: cabins, town shops, ruins, garages, settlement buildings.
        private static List<Bounds> Buildings()
        {
            var list = new List<Bounds>();
            SplineRoadNetwork network = Object.FindObjectsByType<SplineRoadNetwork>(FindObjectsSortMode.None).FirstOrDefault();
            foreach (Collider c in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            {
                if (c is TerrainCollider || c.isTrigger || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                if (network != null && c.transform.IsChildOf(network.transform)) continue;
                Transform top = c.transform.root;
                if (top.name == RootName || top.name == "Player" || top.name == "road") continue;
                string n = c.gameObject.name.ToLowerInvariant();
                if (n == "map" || n == "ground" || n == "terrain" || n.Contains("mountain") || n.Contains("landform") || n.Contains("area")) continue;
                if (c.GetComponentInParent<Rigidbody>() != null) continue; // vehicles, pickups
                Bounds b = c.bounds;
                if (b.size.y < 2.5f || b.size.x > 90f || b.size.z > 90f || Mathf.Max(b.size.x, b.size.z) < 2.5f) continue;
                list.Add(b);
            }
            return list;
        }

        private static bool NearBuilding(List<Bounds> buildings, Vector2 p, float clearance)
        {
            foreach (Bounds b in buildings)
            {
                float dx = Mathf.Max(b.min.x - p.x, 0f, p.x - b.max.x);
                float dz = Mathf.Max(b.min.z - p.y, 0f, p.y - b.max.z);
                if (dx * dx + dz * dz < clearance * clearance) return true;
            }
            return false;
        }

        private static float EdgeDistance(Vector2 p, Bounds map)
        {
            return Mathf.Min(p.x - map.min.x, map.max.x - p.x, p.y - map.min.z, map.max.z - p.y);
        }

        private static Tile TileAt(List<Tile> tiles, Vector2 p)
        {
            foreach (Tile t in tiles)
            {
                float u = (p.x - t.origin.x) / t.size.x, v = (p.y - t.origin.z) / t.size.z;
                if (u > .002f && v > .002f && u < .998f && v < .998f) return t;
            }
            return null;
        }

        private static float Steepness(Tile t, Vector2 p)
        {
            return t.data.GetSteepness((p.x - t.origin.x) / t.size.x, (p.y - t.origin.z) / t.size.z);
        }

        private static float Ground(List<Tile> tiles, Vector2 p)
        {
            Tile t = TileAt(tiles, p);
            if (t == null) return 0f;
            return t.terrain.SampleHeight(new Vector3(p.x, 0f, p.y)) + t.origin.y;
        }

        private static Vector2 World(Tile t, Vector3 normalized)
        {
            return new Vector2(t.origin.x + normalized.x * t.size.x, t.origin.z + normalized.z * t.size.z);
        }

        private static bool NearStructure(Tile tile, Vector2 p, float radius)
        {
            float y = tile.terrain.SampleHeight(new Vector3(p.x, 0f, p.y)) + tile.origin.y;
            foreach (Collider hit in Physics.OverlapSphere(new Vector3(p.x, y + 2f, p.y), radius, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit is TerrainCollider) continue;
                string n = hit.gameObject.name.ToLowerInvariant();
                if (n == "map" || n == "ground" || n == "terrain" || n.Contains("mountain") || n.Contains("landform")) continue;
                return true;
            }
            return false;
        }

        private static void AddTree(Tile tile, Vector2 p, int prototype, Random random, bool tree)
        {
            float u = (p.x - tile.origin.x) / tile.size.x, v = (p.y - tile.origin.z) / tile.size.z;
            float size = Mathf.Lerp(.85f, 1.25f, (float)random.NextDouble());
            if (tree)
            {
                LODGroup lod = tile.data.treePrototypes[prototype].prefab.GetComponent<LODGroup>();
                if (lod != null)
                    size = Mathf.Clamp(Mathf.Lerp(6.2f, 10.5f, (float)random.NextDouble()) / Mathf.Max(1f, lod.size), .8f, 3f);
            }
            tile.instances.Add(new TreeInstance
            {
                position = new Vector3(u, tile.data.GetInterpolatedHeight(u, v) / tile.size.y, v),
                prototypeIndex = prototype,
                widthScale = size * Mathf.Lerp(.9f, 1.1f, (float)random.NextDouble()),
                heightScale = size,
                rotation = (float)random.NextDouble() * Mathf.PI * 2f,
                color = Color.white,
                lightmapColor = Color.white
            });
        }

        // ------------------------------------------------------------------ camps + trails

        private static List<Camp> ChooseCamps(List<Patch> patches, List<Tile> tiles, Bounds map, List<Bounds> reserved,
            Grid roadGrid, List<Vector3> roads, Random random)
        {
            string[] names = { "Hunter's Camp", "Scavenger's Camp", "Survivor's Rest" };
            var camps = new List<Camp>();
            foreach (Patch patch in patches.OrderByDescending(q => q.existing))
            {
                if (camps.Count == 3) break;
                if (camps.Any(c => (c.center - patch.center).magnitude < 550f)) continue;
                var candidates = new List<KeyValuePair<float, Vector2>>();
                for (float rr = 0f; rr <= .5f; rr += .05f)
                for (int a = 0; a < 20; a++)
                {
                    float ang = a * Mathf.PI * 2f / 20f + rr * 3f;
                    Vector2 p = patch.center + new Vector2(Mathf.Cos(ang) * patch.radius.x, Mathf.Sin(ang) * patch.radius.y) * rr;
                    if (EdgeDistance(p, map) < 90f) continue;
                    if (reserved.Any(b => p.x >= b.min.x - 20f && p.x <= b.max.x + 20f && p.y >= b.min.z - 20f && p.y <= b.max.z + 20f)) continue;
                    float road = roadGrid.Nearest(p, 400f);
                    if (road < 70f) continue; // keep camps hidden inside the trees
                    Tile tile = TileAt(tiles, p);
                    if (tile == null || NearStructure(tile, p, 24f)) continue;
                    float lo = float.MaxValue, hi = float.MinValue, steep = 0f;
                    bool ok = true;
                    for (int s = 0; s < 9 && ok; s++)
                    {
                        Vector2 q = p + (s == 0 ? Vector2.zero : new Vector2(Mathf.Cos(s * .785f), Mathf.Sin(s * .785f)) * 11f);
                        Tile qt = TileAt(tiles, q);
                        if (qt == null) { ok = false; break; }
                        float h = Ground(tiles, q);
                        lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
                        steep = Mathf.Max(steep, Steepness(qt, q));
                    }
                    if (!ok || hi - lo > 1.8f || steep > 10f) continue;
                    float score = ForestFactor(patch, p) - rr * .4f - (hi - lo) * .15f - road / 2000f;
                    candidates.Add(new KeyValuePair<float, Vector2>(score, p));
                }
                // best site whose trail to the road stays walkable (grade under 30%)
                Camp chosen = null;
                foreach (var cand in candidates.OrderByDescending(c => c.Key).Take(30))
                {
                    var camp = new Camp { number = camps.Count + 1, name = names[camps.Count], patch = patch, center = cand.Value };
                    BuildTrail(camp, roads, tiles, random);
                    if (camp.maxGrade < .3f && camp.trailLength < 650f) { chosen = camp; break; }
                }
                if (chosen != null) camps.Add(chosen);
            }
            return camps;
        }

        private static void BuildTrail(Camp camp, List<Vector3> roads, List<Tile> tiles, Random random)
        {
            Vector3 nearest = roads.Count > 0 ? roads.OrderBy(r => (new Vector2(r.x, r.y) - camp.center).sqrMagnitude).First()
                : new Vector3(camp.patch.center.x + camp.patch.radius.x * 1.3f, camp.patch.center.y, 0f);
            Vector2 road = new Vector2(nearest.x, nearest.y);
            camp.roadDistance = (road - camp.center).magnitude;
            Vector2 dir = (road - camp.center).normalized;
            camp.toTrail = dir;
            Vector2 start = camp.center + dir * (ClearingRadius - 4f);
            Vector2 end = road - dir * (nearest.z + .5f); // stop at the road edge
            Vector2 perp = new Vector2(-dir.y, dir.x);
            float length = (end - start).magnitude;
            List<Vector2> best = null;
            float bestGrade = float.MaxValue;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                float o1 = (float)(random.NextDouble() * 2 - 1) * Mathf.Min(22f, length * .12f);
                float o2 = (float)(random.NextDouble() * 2 - 1) * Mathf.Min(22f, length * .12f);
                var control = new List<Vector2> { start, Vector2.Lerp(start, end, .33f) + perp * o1, Vector2.Lerp(start, end, .66f) + perp * o2, end };
                List<Vector2> path = CatmullRom(control, 1f);
                float grade = 0f;
                for (int i = 4; i < path.Count; i += 4)
                    grade = Mathf.Max(grade, Mathf.Abs(Ground(tiles, path[i]) - Ground(tiles, path[i - 4])) / 4f);
                if (grade < bestGrade) { bestGrade = grade; best = path; }
            }
            camp.trail = best;
            camp.maxGrade = bestGrade;
            camp.trailLength = 0f;
            for (int i = 1; i < best.Count; i++) camp.trailLength += (best[i] - best[i - 1]).magnitude;
        }

        private static List<Vector2> CatmullRom(List<Vector2> pts, float step)
        {
            var result = new List<Vector2>();
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vector2 p0 = pts[Mathf.Max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Mathf.Min(pts.Count - 1, i + 2)];
                int n = Mathf.Max(2, Mathf.CeilToInt((p2 - p1).magnitude / step));
                for (int k = 0; k < n; k++)
                {
                    float t = k / (float)n, t2 = t * t, t3 = t2 * t;
                    result.Add(.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
                }
            }
            result.Add(pts[pts.Count - 1]);
            return result;
        }

        private static string PaintGround(Tile tile, List<Camp> camps, Grid trailGrid, Random random)
        {
            TerrainData d = tile.data;
            TerrainLayer[] layers = d.terrainLayers;
            int dirt = Array.FindIndex(layers, l => l != null && l.name.Contains("CrackedEarth"));
            if (dirt < 0) dirt = Array.FindIndex(layers, l => l != null && l.name.Contains("Sand"));
            if (dirt < 0) dirt = 0;
            var pts = camps.SelectMany(c => c.trail).Concat(camps.Select(c => c.center)).ToList();
            float margin = 18f;
            float minX = pts.Min(p => p.x) - margin, maxX = pts.Max(p => p.x) + margin;
            float minZ = pts.Min(p => p.y) - margin, maxZ = pts.Max(p => p.y) + margin;
            int res = d.alphamapResolution;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((minX - tile.origin.x) / tile.size.x * res), 0, res);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - tile.origin.x) / tile.size.x * res), 0, res);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - tile.origin.z) / tile.size.z * res), 0, res);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - tile.origin.z) / tile.size.z * res), 0, res);
            if (x1 <= x0 || z1 <= z0) return "";
            float texel = tile.size.x / res;
            float half = Mathf.Max(TrailHalfWidth, texel * .6f);
            float[,,] a = d.GetAlphamaps(x0, z0, x1 - x0, z1 - z0);
            int painted = 0;
            var mask = new float[z1 - z0, x1 - x0];
            for (int z = 0; z < z1 - z0; z++)
            for (int x = 0; x < x1 - x0; x++)
            {
                Vector2 w = new Vector2(tile.origin.x + (x0 + x + .5f) / res * tile.size.x, tile.origin.z + (z0 + z + .5f) / res * tile.size.z);
                float dt = trailGrid.Nearest(w, half + TrailFalloff + 1f);
                float wt = (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(half, half + TrailFalloff, dt))) * .88f;
                foreach (Camp c in camps)
                {
                    float dc = (w - c.center).magnitude;
                    wt = Mathf.Max(wt, (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(7.5f, 12.5f, dc))) * .72f);
                }
                if (wt <= .01f) continue;
                wt *= Mathf.Lerp(.8f, 1f, Mathf.PerlinNoise(w.x * .35f, w.y * .35f));
                mask[z, x] = wt;
                for (int l = 0; l < a.GetLength(2); l++) a[z, x, l] *= 1f - wt;
                a[z, x, dirt] += wt;
                painted++;
            }
            if (painted == 0) return "";
            d.SetAlphamaps(x0, z0, a);

            int grassCleared = 0;
            if (d.detailPrototypes.Length > 0)
            {
                int dr = d.detailResolution;
                int dx0 = Mathf.Clamp(Mathf.FloorToInt((minX - tile.origin.x) / tile.size.x * dr), 0, dr);
                int dx1 = Mathf.Clamp(Mathf.CeilToInt((maxX - tile.origin.x) / tile.size.x * dr), 0, dr);
                int dz0 = Mathf.Clamp(Mathf.FloorToInt((minZ - tile.origin.z) / tile.size.z * dr), 0, dr);
                int dz1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - tile.origin.z) / tile.size.z * dr), 0, dr);
                if (dx1 > dx0 && dz1 > dz0)
                    for (int l = 0; l < d.detailPrototypes.Length; l++)
                    {
                        int[,] layer = d.GetDetailLayer(dx0, dz0, dx1 - dx0, dz1 - dz0, l);
                        for (int z = 0; z < dz1 - dz0; z++)
                        for (int x = 0; x < dx1 - dx0; x++)
                        {
                            if (layer[z, x] == 0) continue;
                            Vector2 w = new Vector2(tile.origin.x + (dx0 + x + .5f) / dr * tile.size.x, tile.origin.z + (dz0 + z + .5f) / dr * tile.size.z);
                            bool clear = trailGrid.Nearest(w, half + .6f) < half + .6f || camps.Any(c => (w - c.center).magnitude < 10f);
                            if (clear) { layer[z, x] = 0; grassCleared++; }
                        }
                        d.SetDetailLayer(dx0, dz0, l, layer);
                    }
            }
            return "Ground " + tile.terrain.name + ": " + painted + " alphamap texels (" + texel.ToString("0.00", CultureInfo.InvariantCulture) +
                " m each) painted with " + (layers.Length > dirt && layers[dirt] != null ? layers[dirt].name : "layer " + dirt) +
                ", grass cells cleared " + grassCleared + "\n";
        }

        private static float PackScale(Material material)
        {
            // A closed oil drum is about 1 m tall; the pack's own units are smaller than metres.
            GameObject barrel = AssetDatabase.LoadAssetAtPath<GameObject>(PackRoot + "SM_Barrel_Closed_01_A.prefab");
            if (barrel == null) return 1f;
            GameObject temp = Object.Instantiate(barrel);
            try
            {
                float h = Combined(temp).size.y;
                return Mathf.Clamp(1f / Mathf.Max(.01f, h), .05f, 50f);
            }
            finally { Object.DestroyImmediate(temp); }
        }

        private static GameObject PrepareFire()
        {
            Directory.CreateDirectory(AssetFolder);
            string path = AssetFolder + "/CampFire_FX.prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null) return existing;
            GameObject original = AssetDatabase.LoadAssetAtPath<GameObject>(FirePrefabPath);
            if (original == null) return null;
            GameObject root = Object.Instantiate(original);
            root.name = "CampFire_FX";
            try
            {
                foreach (MonoBehaviour script in root.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(script);
                foreach (Light light in root.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(light);
                foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = ps.main;
                    main.loop = true;
                    main.playOnAwake = true;
                    main.stopAction = ParticleSystemStopAction.None;
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                }
                foreach (ParticleSystemRenderer renderer in root.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    Material[] materials = renderer.sharedMaterials;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        Material src = materials[i];
                        if (src == null) continue;
                        string matPath = AssetFolder + "/CampFire_" + src.name.Replace('/', '_') + ".mat";
                        Material m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                        if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")); AssetDatabase.CreateAsset(m, matPath); }
                        m.SetTexture("_BaseMap", src.mainTexture);
                        Color color = src.HasProperty("_TintColor") ? src.GetColor("_TintColor") : src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white;
                        m.SetColor("_BaseColor", color);
                        m.SetFloat("_Surface", 1f);
                        m.SetFloat("_Blend", 2f);
                        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                        m.SetFloat("_DstBlend", (float)BlendMode.One);
                        m.SetFloat("_ZWrite", 0f);
                        m.SetFloat("_Cull", 0f);
                        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                        m.renderQueue = (int)RenderQueue.Transparent;
                        EditorUtility.SetDirty(m);
                        materials[i] = m;
                    }
                    renderer.sharedMaterials = materials;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
                return PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // Polar placement in camp space: angle 0 points along the trail, radius in metres.
        private struct Item
        {
            public string prefab; public float angle, radius; public int facing; // 0 random, 1 face fire, 2 tangent
            public string onTopOf;
            public Item(string prefab, float angle, float radius, int facing, string onTopOf = null)
            { this.prefab = prefab; this.angle = angle; this.radius = radius; this.facing = facing; this.onTopOf = onTopOf; }
        }

        private static void BuildCamp(Transform root, Camp camp, List<Tile> tiles, Material material, GameObject fire,
            float scale, Random random, HashSet<string> missing)
        {
            float y = Ground(tiles, camp.center);
            var group = new GameObject("Camp " + camp.number + " - " + camp.name);
            group.transform.SetParent(root, false);
            group.transform.position = new Vector3(camp.center.x, y, camp.center.y);
            group.transform.rotation = Quaternion.LookRotation(new Vector3(camp.toTrail.x, 0f, camp.toTrail.y));

            var items = new List<Item>
            {
                new Item("Bonfire_01", 0f, 0f, 0),
                new Item("SM_Log_laying", 120f, 2.7f, 2), new Item("SM_Log_laying", 180f, 2.8f, 2), new Item("SM_Log_laying", 240f, 2.7f, 2),
                new Item("Pan", 40f, 1.3f, 0),
                new Item("Canned_food_A_01", 180f, 2.8f, 0, "SM_Log_laying#2"),
                new Item("Flask", 205f, 3.6f, 0),
                new Item("SM_FIREWOOD_LAYING", 285f, 5.4f, 2), new Item("SM_Woods_02", 305f, 4.6f, 0),
                new Item("SM_Barrel_Open_01", 70f, 6.4f, 0), new Item("SM_Canister_01", 82f, 7.4f, 0),
            };
            if (camp.number == 1)
                items.AddRange(new[]
                {
                    new Item("Tent_A_01", 150f, 7.2f, 1), new Item("Assembled_Tent_A", 222f, 7.4f, 1),
                    new Item("Meat_01", 40f, 1.3f, 0, "Pan"),
                    new Item("SM_Log", 330f, 6.2f, 0), new Item("SM_Camping_Axe", 330f, 6.2f, 0, "SM_Log"),
                    new Item("SM_Fishing_Rod", 100f, 5.2f, 2),
                });
            else if (camp.number == 2)
                items.AddRange(new[]
                {
                    new Item("Tent_A_01", 180f, 7.4f, 1), new Item("Assembled_Tent_A", 205f, 6.2f, 2),
                    new Item("SM_Workbench", 300f, 7.6f, 1), new Item("SM_Chainsaw", 300f, 7.6f, 0, "SM_Workbench"),
                    new Item("SM_Scrap_Metal_02", 330f, 6.4f, 0), new Item("SM_Pallet_01", 45f, 8.4f, 0),
                    new Item("SM_GAS_CYLINDER_01", 95f, 6.8f, 0), new Item("SM_Barrel_Closed_01_A", 108f, 7.3f, 0),
                });
            else
                items.AddRange(new[]
                {
                    new Item("Assembled_Tent_A", 150f, 7.2f, 1), new Item("Tent_A_01", 215f, 7.6f, 1),
                    new Item("SM_Pallet_03", 300f, 6.6f, 2), new Item("SM_THE_CLOTH", 300f, 6.6f, 0, "SM_Pallet_03"),
                    new Item("SM_Hammer", 300f, 6.6f, 0, "SM_Pallet_03"), new Item("Canned_food_B_01", 45f, 1.4f, 0),
                    new Item("SM_GAS_CYLINDER_02", 95f, 6.6f, 0),
                });

            var placed = new Dictionary<string, GameObject>();
            var counts = new Dictionary<string, int>();
            foreach (Item item in items)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PackRoot + item.prefab + ".prefab");
                if (prefab == null) { missing.Add(item.prefab); continue; }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, group.transform);
                go.transform.localScale = go.transform.localScale * scale;
                // The pack's tents are tiny next to its barrels; size them for a person, and make the upright log a stump.
                float wantHeight = item.prefab == "Tent_A_01" ? 1.9f : item.prefab == "Assembled_Tent_A" ? .55f : item.prefab == "SM_Log" ? .6f : 0f;
                if (wantHeight > 0f)
                {
                    float h = Combined(go).size.y;
                    if (h > .01f) go.transform.localScale *= wantHeight / h;
                }
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = material;
                    r.sharedMaterials = mats;
                }
                float rad = item.angle * Mathf.Deg2Rad;
                Vector3 local = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)) * item.radius;
                Vector3 world = group.transform.TransformPoint(local);
                Vector2 xz = new Vector2(world.x, world.z);
                Bounds b0 = Combined(go);
                bool longX = b0.size.x > b0.size.z;
                float yaw;
                Vector3 toFire = group.transform.position - world; toFire.y = 0f;
                if (item.facing == 1 && toFire.sqrMagnitude > .01f) yaw = Quaternion.LookRotation(toFire).eulerAngles.y;
                else if (item.facing == 2 && toFire.sqrMagnitude > .01f)
                {
                    Vector3 tangent = Vector3.Cross(Vector3.up, toFire);
                    yaw = Quaternion.LookRotation(tangent).eulerAngles.y;
                    if (longX) yaw -= 90f; // long axis is X, turn it onto the tangent
                }
                else yaw = (float)random.NextDouble() * 360f;
                go.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * prefab.transform.rotation;
                go.transform.position = new Vector3(xz.x, 0f, xz.y);
                Bounds b = Combined(go);
                float baseY;
                if (item.onTopOf != null && placed.TryGetValue(item.onTopOf, out GameObject under))
                {
                    Bounds ub = Combined(under);
                    baseY = ub.max.y;
                    Vector3 c = ub.center + new Vector3((float)(random.NextDouble() - .5) * ub.size.x * .3f, 0f, (float)(random.NextDouble() - .5) * ub.size.z * .3f);
                    go.transform.position = new Vector3(c.x, 0f, c.z);
                    b = Combined(go);
                }
                else
                {
                    baseY = float.MaxValue;
                    foreach (Vector2 o in new[] { Vector2.zero, new Vector2(b.extents.x, b.extents.z), new Vector2(-b.extents.x, b.extents.z),
                                 new Vector2(b.extents.x, -b.extents.z), new Vector2(-b.extents.x, -b.extents.z) })
                        baseY = Mathf.Min(baseY, Ground(tiles, new Vector2(b.center.x + o.x, b.center.z + o.y)));
                    baseY -= .04f;
                }
                go.transform.position += Vector3.up * (baseY - b.min.y);
                counts[item.prefab] = counts.TryGetValue(item.prefab, out int k) ? k + 1 : 1;
                placed[item.prefab + "#" + counts[item.prefab]] = go;
                placed[item.prefab] = go;
                if (LooseProps.Contains(item.prefab)) MakeLoose(go);
                else GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
            }

            if (placed.TryGetValue("Bonfire_01", out GameObject bonfire))
            {
                Bounds fb = Combined(bonfire);
                if (fire != null)
                {
                    var fx = (GameObject)PrefabUtility.InstantiatePrefab(fire, group.transform);
                    fx.transform.position = new Vector3(fb.center.x, fb.min.y + fb.size.y * .35f, fb.center.z);
                    fx.transform.localScale = Vector3.one * Mathf.Clamp(Mathf.Max(fb.size.x, fb.size.z) * .45f, .3f, 1.2f);
                }
                var lightGo = new GameObject("Campfire Light");
                lightGo.transform.SetParent(group.transform, false);
                lightGo.transform.position = new Vector3(fb.center.x, fb.max.y + .6f, fb.center.z);
                Light light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1f, .58f, .28f);
                light.range = 13f;
                light.intensity = 2.4f;
                light.shadows = LightShadows.None;
                lightGo.AddComponent<CampfireFlicker>().baseIntensity = 2.4f;
            }

            // trail head marker + a few fallen logs beside the trail
            var head = new GameObject("Trail Head");
            head.transform.SetParent(group.transform, false);
            Vector2 last = camp.trail[camp.trail.Count - 1], prev = camp.trail[Mathf.Max(0, camp.trail.Count - 6)];
            Vector2 into = (prev - last).normalized;
            head.transform.position = new Vector3(last.x, Ground(tiles, last), last.y);
            head.transform.rotation = Quaternion.LookRotation(new Vector3(into.x, 0f, into.y));
            GameObject log = AssetDatabase.LoadAssetAtPath<GameObject>(PackRoot + "SM_Log_laying.prefab");
            var trailProps = new GameObject("Trail Props");
            trailProps.transform.SetParent(group.transform, false);
            if (log != null)
                for (int i = 30; i < camp.trail.Count - 15; i += 38)
                {
                    if (random.NextDouble() > .65) continue;
                    Vector2 p = camp.trail[i], q = camp.trail[Mathf.Min(camp.trail.Count - 1, i + 3)];
                    Vector2 along = (q - p).normalized, side = new Vector2(-along.y, along.x) * (random.NextDouble() < .5 ? 1f : -1f);
                    Vector2 at = p + side * (TrailHalfWidth + 2.2f);
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(log, trailProps.transform);
                    go.transform.localScale *= scale;
                    foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                        r.sharedMaterials = r.sharedMaterials.Select(_ => material).ToArray();
                    Bounds b0 = Combined(go);
                    float yaw = Quaternion.LookRotation(new Vector3(along.x, 0f, along.y)).eulerAngles.y + (float)(random.NextDouble() * 30 - 15);
                    if (b0.size.x > b0.size.z) yaw -= 90f;
                    go.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * log.transform.rotation;
                    go.transform.position = new Vector3(at.x, 0f, at.y);
                    Bounds b = Combined(go);
                    go.transform.position += Vector3.up * (Ground(tiles, at) - .05f - b.min.y);
                }
        }

        private static void MakeLoose(GameObject go)
        {
            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Collider existing = mf.GetComponent<Collider>();
                if (existing is MeshCollider mc) { mc.convex = true; continue; }
                if (existing != null) continue;
                var collider = mf.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = mf.sharedMesh;
                collider.convex = true;
            }
            if (go.GetComponentInChildren<Collider>() == null) go.AddComponent<BoxCollider>();
            Bounds b = Combined(go);
            Rigidbody body = go.GetComponent<Rigidbody>();
            if (body == null) body = go.AddComponent<Rigidbody>();
            body.mass = Mathf.Clamp(b.size.x * b.size.y * b.size.z * 250f, .3f, 12f);
            body.useGravity = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            go.transform.position += Vector3.up * .03f; // settle onto the ground/log on the first frames
            GameObjectUtility.SetStaticEditorFlags(go, 0);
        }

        private static Bounds Combined(GameObject go)
        {
            Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        private static Transform FindCamp(int number)
        {
            GameObject root = GameObject.Find(RootName);
            if (root == null) return null;
            foreach (Transform child in root.transform)
                if (child.name.StartsWith("Camp " + number + " ")) return child;
            return null;
        }

        private static string BackupAll(Scene scene)
        {
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene before the backup.");
            AssetDatabase.SaveAssets();
            string folder = "Backups/ForestCamps_" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(folder);
            File.Copy(ScenePath, folder + "/ExplorationBlockout.unity", true);
            foreach (Terrain t in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                string path = AssetDatabase.GetAssetPath(t.terrainData);
                File.Copy(path, folder + "/" + Path.GetFileName(path), true);
            }
            return folder;
        }

        private static void Shot(Vector3 from, Vector3 at, float fov, string file)
        {
            var go = new GameObject("ForestCamps Capture");
            go.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                Camera cam = go.AddComponent<Camera>();
                cam.transform.position = from;
                cam.transform.LookAt(at);
                cam.fieldOfView = fov;
                cam.nearClipPlane = .2f;
                cam.farClipPlane = 1500f;
                var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
                var request = new RenderPipeline.StandardRequest { destination = rt };
                if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                else { cam.targetTexture = rt; cam.Render(); cam.targetTexture = null; }
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                rt.Release();
                Object.DestroyImmediate(rt);
            }
            finally { Object.DestroyImmediate(go); }
        }

        private static string F(Vector2 v)
        {
            return "(" + v.x.ToString("0", CultureInfo.InvariantCulture) + ", " + v.y.ToString("0", CultureInfo.InvariantCulture) + ")";
        }
    }
}
