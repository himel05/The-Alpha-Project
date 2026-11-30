using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace AlphaProject.Editor
{
    public static partial class RoadsideBuildings
    {
        private const string Request = "Temp/RoadsideBuildings.request";
        private const string Report = "Tools/RoadsideBuildings/audit.txt";
        private const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
        private const string RootName = "07 Roadside Permanent Buildings";
        private static readonly string[] BuildingPaths = {
            "Assets/WoodsLifestyle/Prefabs/Cabins/Cabin_01.prefab",
            "Assets/WoodsLifestyle/Prefabs/Cabins/Cabin_02.prefab",
            "Assets/WoodsLifestyle/Prefabs/Cabins/Cabin_03.prefab"
        };

        [InitializeOnLoadMethod]
        private static void Initialize() { EditorApplication.update += ProcessRequest; }

        private static void ProcessRequest()
        {
            if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode) return;
            string command;
            try
            {
                command = File.ReadAllText(Request).Trim();
                File.Delete(Request);
            }
            catch (IOException) { return; } // The request writer may still hold the file.
            try
            {
                if (command == "audit") Audit();
                else if (command == "build") Build();
                else if (command == "repair") RepairMaterials();
                else if (command == "ruins") AddRuins();
                else if (command == "ruins-close") FrameRuins(true);
                else if (command == "ruins-overview") FrameRuins(false);
                else if (command == "style-audit") AuditWastelandStyle();
                else if (command == "style") ApplyWastelandStyle();
                else if (command == "style-view") ViewWastelandVillage();
                else if (command == "style-close") ViewWastelandVillage(true);
                else if (command == "style-polish") PolishWastelandVillage();
                else if (command == "roads-layout-audit") AuditRoadLayout();
                else if (command == "roads-layout") RedesignVillageRoads();
                else if (command == "roads-layout-view") ViewDenseVillageRoads(false);
                else if (command == "roads-layout-junction") ViewDenseVillageRoads(true);
                else if (command == "roads-layout-finish") FinishDenseVillageRoads();
                else if (command == "roads-layout-debug") {
                    var network=UnityEngine.Object.FindAnyObjectByType<SplineRoadNetwork>();
                    ValidateDenseRoadLayout(network,network.GetComponent<SplineContainer>(),new StringBuilder());
                }
                else if (command == "roads-sidewalk-audit") AuditSidewalkGeometry();
            }
            catch (Exception e)
            {
                Directory.CreateDirectory("Tools/RoadsideBuildings");
                File.WriteAllText("Tools/RoadsideBuildings/error.txt", e.ToString());
                Debug.LogException(e);
            }
        }

        [MenuItem("Alpha Project/Environment/Audit Roadside Building Sites")]
        public static void Audit()
        {
            var scene = SceneManager.GetActiveScene();
            var sb = new StringBuilder("Scene: " + scene.path + " dirty=" + scene.isDirty + "\n");
            foreach (var go in scene.GetRootGameObjects())
                sb.AppendLine("ROOT " + go.name + " " + go.transform.position);
            foreach (var terrain in Terrain.activeTerrains)
                sb.AppendLine("TERRAIN " + terrain.name + " origin=" + terrain.transform.position + " size=" + terrain.terrainData.size);
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
            foreach (var t in all.Where(t => t.name.IndexOf("area", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                             t.name.IndexOf("settlement", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                             t.name.IndexOf("house", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var renderer = t.GetComponent<Renderer>();
                sb.AppendLine("SITE " + t.name + " pos=" + t.position + " scale=" + t.lossyScale +
                              (renderer == null ? "" : " bounds=" + renderer.bounds));
            }
            foreach (var root in scene.GetRootGameObjects().Where(g =>
                         g.name == "Exploration Map" || g.name == "main settlement" ||
                         g.name == "out side house" || g.name == "road"))
                foreach (Transform child in root.transform)
                    sb.AppendLine("CHILD " + root.name + "/" + child.name + " pos=" + child.position +
                                  " renderers=" + child.GetComponentsInChildren<Renderer>(true).Length);
            var road = all.Select(t => t.GetComponent<SplineRoadNetwork>()).FirstOrDefault(x => x != null);
            if (road != null)
            {
                var container = road.GetComponent<SplineContainer>();
                var serialized = new SerializedObject(road);
                var widths = serialized.FindProperty("splineWidths");
                sb.AppendLine("ROAD splines=" + container.Splines.Count + " pos=" + road.transform.position);
                for (int i = 0; i < container.Splines.Count; i++)
                {
                    sb.Append("ROAD " + i + " width=" + (i < widths.arraySize ? widths.GetArrayElementAtIndex(i).floatValue : 9f));
                    for (int j = 0; j <= 4; j++)
                        sb.Append(" p" + j + "=" + container.transform.TransformPoint((Vector3)container.Splines[i].EvaluatePosition(j / 4f)));
                    sb.AppendLine();
                }
            }
            string[] paths = {
                "Assets/WoodsLifestyle/Prefabs/Cabins/Cabin_01.prefab",
                "Assets/WoodsLifestyle/Prefabs/Cabins/Cabin_02.prefab",
                "Assets/WoodsLifestyle/Prefabs/Cabins/Cabin_03.prefab",
                "Assets/Lowpoly Forest Pack/Prefabs/Cabin.prefab",
                "Assets/Scenes/CatBorg Studio/3D Pirates Lowpoly Pack/Prefabs/01_House_1.prefab",
                "Assets/Scenes/CatBorg Studio/3D Pirates Lowpoly Pack/Prefabs/01_House_3.prefab"
            };
            foreach (string path in paths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) { sb.AppendLine("PREFAB MISSING " + path); continue; }
                var renderers = prefab.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0) continue;
                Bounds bounds = renderers[0].bounds;
                foreach (var r in renderers.Skip(1)) bounds.Encapsulate(r.bounds);
                sb.AppendLine("PREFAB " + path + " bounds=" + bounds + " renderers=" + renderers.Length);
            }
            Directory.CreateDirectory("Tools/RoadsideBuildings");
            File.WriteAllText(Report, sb.ToString());
            Debug.Log("Roadside building audit: " + Report);
        }

        private struct Candidate
        {
            public string district;
            public int spline;
            public float t, side, offset;
            public Vector2 point;
            public bool usesRoad;
            public Candidate(string district, int spline, float t, float side, float offset)
            { this.district = district; this.spline = spline; this.t = t; this.side = side; this.offset = offset; point = Vector2.zero; usesRoad = true; }
            public Candidate(string district, float x, float z)
            { this.district = district; spline = 0; t = side = offset = 0; point = new Vector2(x, z); usesRoad = false; }
        }

        private struct RoadSegment
        {
            public Vector2 a, b;
            public float radius;
            public RoadSegment(Vector2 a, Vector2 b, float radius)
            { this.a = a; this.b = b; this.radius = radius; }
        }

        [MenuItem("Alpha Project/Environment/Place Roadside Permanent Buildings")]
        public static void Build()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("Open ExplorationBlockout before placing buildings.");
            if (GameObject.Find(RootName) != null) { Debug.Log("Roadside buildings already exist; existing placements preserved."); return; }
            var prefabs = BuildingPaths.Select(path => AssetDatabase.LoadAssetAtPath<GameObject>(path)).ToArray();
            if (prefabs.Any(p => p == null)) throw new InvalidOperationException("A permanent cabin prefab is missing.");
            var network = UnityEngine.Object.FindFirstObjectByType<SplineRoadNetwork>();
            if (network == null) throw new InvalidOperationException("Spline road network is missing.");
            var splines = network.GetComponent<SplineContainer>();
            if (splines == null || splines.Splines.Count < 26) throw new InvalidOperationException("Expected the connected road network.");
            var roads = RoadSegments(network, splines);
            var existing = new List<Bounds>();
            var map = GameObject.Find("Exploration Map");
            if (map == null) throw new InvalidOperationException("Exploration Map is missing.");
            foreach (var renderer in map.GetComponentsInChildren<Renderer>(true))
                if (renderer.name != "area" && renderer.bounds.size.y > .25f) existing.Add(renderer.bounds);
            var areas = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Renderer>(true))
                .Where(r => r.name.IndexOf("area", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToArray();
            Material buildingMaterial = CabinMaterial();

            // Keep a copy of all current user edits before changing the scene.
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene);
            Directory.CreateDirectory("Backups");
            string backup = "Backups/ExplorationBlockout-before-roadside-buildings-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".unity";
            File.Copy(ScenePath, backup);

            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Place roadside permanent buildings");
            var groups = new Dictionary<string, Transform>();
            var report = new StringBuilder("Roadside permanent buildings\nScene backup: " + backup + "\n");
            int placed = 0, inside = 0, outside = 0;
            try
            {
                foreach (var candidate in Candidates())
                {
                    Vector2 point = candidate.point;
                    Vector2 forward;
                    if (candidate.usesRoad)
                    {
                        Vector3 middle = splines.transform.TransformPoint((Vector3)splines.Splines[candidate.spline].EvaluatePosition(candidate.t));
                        Vector3 before = splines.transform.TransformPoint((Vector3)splines.Splines[candidate.spline].EvaluatePosition(Mathf.Max(0, candidate.t - .005f)));
                        Vector3 after = splines.transform.TransformPoint((Vector3)splines.Splines[candidate.spline].EvaluatePosition(Mathf.Min(1, candidate.t + .005f)));
                        Vector2 tangent = new Vector2(after.x - before.x, after.z - before.z).normalized;
                        Vector2 lateral = new Vector2(-tangent.y, tangent.x) * candidate.side;
                        point = new Vector2(middle.x, middle.z) + lateral * candidate.offset;
                        forward = -lateral;
                    }
                    else
                    {
                        RoadSegment nearest = NearestRoad(point, roads);
                        Vector2 closest = Closest(point, nearest.a, nearest.b);
                        forward = (closest - point).normalized;
                    }
                    string reason = CheckSite(point, roads, existing);
                    if (reason != null) { report.AppendLine("SKIP " + candidate.district + " " + point + " " + reason); continue; }
                    if (!groups.TryGetValue(candidate.district, out Transform group))
                    {
                        group = new GameObject(candidate.district).transform;
                        group.SetParent(root.transform, false);
                        groups.Add(candidate.district, group);
                    }
                    GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[placed % prefabs.Length], scene);
                    Undo.RegisterCreatedObjectUndo(instance, "Place roadside permanent building");
                    instance.name = "Permanent House " + (placed + 1).ToString("D2") + " (" + prefabs[placed % prefabs.Length].name + ")";
                    instance.transform.SetParent(group, true);
                    instance.transform.position = new Vector3(point.x, 0, point.y);
                    instance.transform.rotation = Quaternion.LookRotation(new Vector3(forward.x, 0, forward.y), Vector3.up);
                    instance.transform.localScale = Vector3.one * (placed % 3 == 2 ? 2.0f : 2.15f);
                    SetCabinMaterial(instance, buildingMaterial);
                    Bounds bounds = CombinedBounds(instance);
                    float ground = PlacementGround(point, areas);
                    instance.transform.position += Vector3.up * (ground - bounds.min.y + .03f);
                    bounds = CombinedBounds(instance);
                    if (NearBounds(bounds, existing, 2f))
                    {
                        Undo.DestroyObjectImmediate(instance);
                        report.AppendLine("SKIP " + candidate.district + " " + point + " overlaps structure");
                        continue;
                    }
                    var collider = instance.AddComponent<BoxCollider>();
                    collider.center = instance.transform.InverseTransformPoint(bounds.center);
                    collider.size = new Vector3(bounds.size.x / instance.transform.lossyScale.x,
                        bounds.size.y / instance.transform.lossyScale.y,
                        bounds.size.z / instance.transform.lossyScale.z);
                    existing.Add(bounds);
                    bool inArea = areas.Any(a => ContainsXZ(a.bounds, point));
                    if (inArea) inside++; else outside++;
                    report.AppendLine("PLACE " + instance.name + " " + candidate.district + " " + point +
                        " ground=" + ground.ToString("F2") + " area=" + (inArea ? "inside" : "outside"));
                    placed++;
                }
                if (placed < 15 || inside < 5 || outside < 5)
                    throw new InvalidOperationException("Too few valid building sites: " + placed + " total, " + inside + " inside, " + outside + " outside.");
                report.AppendLine("TOTAL " + placed + " buildings; inside areas=" + inside + "; outside areas=" + outside);
                Directory.CreateDirectory("Tools/RoadsideBuildings");
                File.WriteAllText("Tools/RoadsideBuildings/placement.txt", report.ToString());
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log("Placed " + placed + " permanent roadside buildings. See Tools/RoadsideBuildings/placement.txt");
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(root);
                File.WriteAllText("Tools/RoadsideBuildings/placement-failed.txt", report.ToString());
                throw;
            }
        }

        private static IEnumerable<Candidate> Candidates()
        {
            // Both sides of the small streets within and just beyond the exploration area.
            foreach (float t in new[] { .12f, .32f, .54f, .77f })
                foreach (float side in new[] { -1f, 1f }) yield return new Candidate("Exploration Area", 14, t, side, 24f);
            foreach (float t in new[] { .18f, .48f, .78f })
                yield return new Candidate("Exploration Area", 16, t, -1f, 22f);
            foreach (float t in new[] { .16f, .46f, .76f })
                yield return new Candidate("Exploration Area", 17, t, 1f, 22f);
            foreach (float t in new[] { .20f, .50f, .82f })
                yield return new Candidate("Exploration Area", 25, t, 1f, 25f);
            // The main junction and its connecting roads form the permanent settlement edge.
            foreach (float t in new[] { .05f, .13f, .22f })
                foreach (float side in new[] { -1f, 1f }) yield return new Candidate("Main Junction", 0, t, side, 31f);
            foreach (float t in new[] { .06f, .15f })
                foreach (float side in new[] { -1f, 1f }) yield return new Candidate("Main Junction", 1, t, side, 31f);
            foreach (float t in new[] { .83f, .91f })
                yield return new Candidate("Main Junction", 2, t, 1f, 31f);
            // At the gunner area the westbound road runs beside the area edge.
            foreach (float t in new[] { .005f, .04f, .09f, .15f })
                foreach (float side in new[] { -1f, 1f }) yield return new Candidate("Gunner Settlement", 5, t, side, 31f);
            foreach (Vector2 p in new[] { new Vector2(663f, 1872f), new Vector2(700f, 1852f),
                       new Vector2(687f, 1903f), new Vector2(646f, 1900f) })
                yield return new Candidate("Gunner Settlement", p.x, p.y);
            // Houses in and beyond the detached area, with a clear approach to the long road.
            foreach (Vector2 p in new[] { new Vector2(-330f, -355f), new Vector2(-294f, -355f),
                       new Vector2(-260f, -355f), new Vector2(-334f, -315f),
                       new Vector2(-295f, -315f), new Vector2(-255f, -315f),
                       new Vector2(-375f, -330f), new Vector2(-215f, -330f) })
                yield return new Candidate("Outside House Area", p.x, p.y);
            // A few buildings on the wider road beyond the area boundaries.
            foreach (float t in new[] { .28f, .42f, .58f, .72f })
                yield return new Candidate("Eastern Connecting Road", 15, t, -1f, 26f);
        }

        private static List<RoadSegment> RoadSegments(SplineRoadNetwork network, SplineContainer container)
        {
            var result = new List<RoadSegment>();
            var widths = new SerializedObject(network).FindProperty("splineWidths");
            for (int i = 0; i < container.Splines.Count; i++)
            {
                float width = i < widths.arraySize ? widths.GetArrayElementAtIndex(i).floatValue : 9f;
                Vector3 previous = container.transform.TransformPoint((Vector3)container.Splines[i].EvaluatePosition(0));
                for (int j = 1; j <= 160; j++)
                {
                    Vector3 current = container.transform.TransformPoint((Vector3)container.Splines[i].EvaluatePosition(j / 160f));
                    result.Add(new RoadSegment(new Vector2(previous.x, previous.z), new Vector2(current.x, current.z), width * .5f));
                    previous = current;
                }
            }
            return result;
        }

        private static string CheckSite(Vector2 point, List<RoadSegment> roads, List<Bounds> existing)
        {
            float distance = float.MaxValue;
            foreach (var segment in roads)
                distance = Mathf.Min(distance, Vector2.Distance(point, Closest(point, segment.a, segment.b)) - segment.radius);
            if (distance < 12f) return "too close to road (" + distance.ToString("F1") + "m)";
            if (distance > 95f) return "not beside a road (" + distance.ToString("F1") + "m)";
            var center = new Bounds(new Vector3(point.x, 0, point.y), new Vector3(18, 10, 18));
            if (NearBounds(center, existing, 3f)) return "near an existing structure";
            float min = float.MaxValue, max = float.MinValue;
            foreach (Vector2 offset in new[] { new Vector2(-7,-7), new Vector2(-7,7), new Vector2(7,-7), new Vector2(7,7) })
            {
                float height = Ground(point + offset);
                min = Mathf.Min(min, height); max = Mathf.Max(max, height);
            }
            if (max - min > 2.5f) return "ground is too steep (" + (max - min).ToString("F1") + "m)";
            return null;
        }

        private static float Ground(Vector2 point)
        {
            foreach (var terrain in Terrain.activeTerrains)
            {
                Vector3 origin = terrain.transform.position, size = terrain.terrainData.size;
                if (point.x >= origin.x && point.x <= origin.x + size.x && point.y >= origin.z && point.y <= origin.z + size.z)
                    return terrain.SampleHeight(new Vector3(point.x, 0, point.y)) + origin.y;
            }
            throw new InvalidOperationException("Building site is outside terrain: " + point);
        }

        private static float PlacementGround(Vector2 point, Renderer[] areas)
        {
            float ground = Ground(point);
            foreach (Renderer area in areas)
                if (area.enabled && ContainsXZ(area.bounds, point)) ground = Mathf.Max(ground, area.bounds.center.y);
            return ground;
        }

        private static Material CabinMaterial()
        {
            const string destination = "Assets/Environment/RoadsideBuildings/Materials/Woods Cabin URP.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(destination);
            if (material != null) return material;
            Material original = AssetDatabase.LoadAssetAtPath<Material>("Assets/WoodsLifestyle/Materials/FullRange_All_01.mat");
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (original == null || shader == null) throw new InvalidOperationException("Cabin material or URP Lit shader is missing.");
            Directory.CreateDirectory("Assets/Environment/RoadsideBuildings/Materials");
            AssetDatabase.Refresh();
            material = new Material(shader) { name = "Woods Cabin URP" };
            material.SetTexture("_BaseMap", original.GetTexture("_MainTex"));
            material.SetColor("_BaseColor", original.GetColor("_Color"));
            material.SetFloat("_Smoothness", 0.05f);
            material.SetFloat("_Metallic", 0f);
            AssetDatabase.CreateAsset(material, destination);
            AssetDatabase.SaveAssets();
            return material;
        }

        private static void SetCabinMaterial(GameObject building, Material material)
        {
            foreach (Renderer renderer in building.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = material;
                renderer.sharedMaterials = materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
        }

        [MenuItem("Alpha Project/Environment/Repair Roadside Building Materials")]
        public static void RepairMaterials()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("Open ExplorationBlockout first.");
            GameObject root = GameObject.Find(RootName);
            if (root == null) throw new InvalidOperationException("Roadside buildings have not been placed.");
            Material material = CabinMaterial();
            Renderer[] areas = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Renderer>(true))
                .Where(r => r.name.IndexOf("area", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            int count = 0, raised = 0;
            foreach (Transform district in root.transform)
                foreach (Transform house in district)
                {
                    if (!house.name.StartsWith("Permanent House ")) continue;
                    SetCabinMaterial(house.gameObject, material);
                    Vector2 point = new Vector2(house.position.x, house.position.z);
                    float delta = PlacementGround(point, areas) + .03f - CombinedBounds(house.gameObject).min.y;
                    if (Mathf.Abs(delta) > .05f)
                    {
                        house.position += Vector3.up * delta;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(house);
                        raised++;
                    }
                    count++;
                }
            if (count == 0) throw new InvalidOperationException("No permanent houses found under the root.");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            File.WriteAllText("Tools/RoadsideBuildings/material-repair.txt",
                "URP material: " + AssetDatabase.GetAssetPath(material) + "\nHouses updated: " + count + "\nGround alignment adjusted: " + raised + "\n");
            Debug.Log("Repaired URP material on " + count + " permanent houses; adjusted height on " + raised + ".");
        }

        private static Vector2 Closest(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 line = b - a;
            float t = line.sqrMagnitude < .001f ? 0 : Mathf.Clamp01(Vector2.Dot(p - a, line) / line.sqrMagnitude);
            return a + line * t;
        }

        private static RoadSegment NearestRoad(Vector2 p, List<RoadSegment> roads)
        {
            RoadSegment nearest = roads[0]; float best = float.MaxValue;
            foreach (var road in roads)
            {
                float d = Vector2.SqrMagnitude(p - Closest(p, road.a, road.b));
                if (d < best) { best = d; nearest = road; }
            }
            return nearest;
        }

        private static bool NearBounds(Bounds candidate, List<Bounds> existing, float margin)
        {
            foreach (Bounds bounds in existing)
                if (candidate.min.x < bounds.max.x + margin && candidate.max.x > bounds.min.x - margin &&
                    candidate.min.z < bounds.max.z + margin && candidate.max.z > bounds.min.z - margin) return true;
            return false;
        }

        private static bool ContainsXZ(Bounds bounds, Vector2 point) =>
            point.x >= bounds.min.x && point.x <= bounds.max.x && point.y >= bounds.min.z && point.y <= bounds.max.z;

        private static Bounds CombinedBounds(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            Bounds bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return bounds;
        }
    }
}
