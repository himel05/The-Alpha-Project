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
        private const string RuinsRoot = "08 Roadside Ruined Buildings";
        private static readonly string[] RuinSources = {
            "01 Ruined Corner Shop", "02 Collapsed Two Storey House",
            "03 Abandoned Workshop", "04 Ruined Northern Storehouse"
        };

        [MenuItem("Alpha Project/Environment/Add Roadside Ruined Buildings")]
        public static void AddRuins()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open ExplorationBlockout in edit mode.");
            if (GameObject.Find(RuinsRoot) != null)
            { Debug.Log("Roadside ruins already exist; current edits preserved."); return; }

            Transform[] originals = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
            GameObject[] sources = RuinSources.Select(name => originals.FirstOrDefault(t => t.name == name)?.gameObject).ToArray();
            if (sources.Any(g => g == null)) throw new InvalidOperationException("An existing ruined building template is missing.");
            foreach (GameObject source in sources)
                if (source.GetComponentsInChildren<MeshFilter>().Any(f => f.sharedMesh == null))
                    throw new InvalidOperationException("Missing source mesh: " + source.name);
            var originalMatrices = originals.ToDictionary(t => t, t => t.localToWorldMatrix);
            Renderer[] areas = originals.Select(t => t.GetComponent<Renderer>()).Where(r => r != null &&
                r.name.IndexOf("area", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            var network = originals.Select(t => t.GetComponent<SplineRoadNetwork>()).FirstOrDefault(n => n != null);
            if (network == null) throw new InvalidOperationException("Road network missing.");
            var container = network.GetComponent<SplineContainer>();
            List<RoadSegment> roads = RoadSegments(network, container);

            var occupied = new List<Bounds>();
            foreach (string name in new[] { "Exploration Map", RootName, "HoundGarage" })
            {
                GameObject existing = GameObject.Find(name);
                if (existing == null) continue;
                occupied.AddRange(existing.GetComponentsInChildren<Renderer>(true)
                    .Where(r => !areas.Contains(r) && r.bounds.size.y > .2f).Select(r => r.bounds));
            }
            occupied.AddRange(sources.Select(CombinedBounds));
            Vector2[] trees = Terrain.activeTerrains.SelectMany(terrain => terrain.terrainData.treeInstances.Select(tree =>
            {
                Vector3 world = terrain.transform.position + Vector3.Scale(tree.position, terrain.terrainData.size);
                return new Vector2(world.x, world.z);
            })).ToArray();

            Directory.CreateDirectory("Backups");
            Directory.CreateDirectory("Tools/RoadsideBuildings");
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the current scene before adding ruins.");
            string backup = "Backups/ExplorationBlockout-before-ruins-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".unity";
            File.Copy(ScenePath, backup);
            var report = new StringBuilder("Permanent ruined buildings using existing district mesh/material assets\nBackup: " + backup + "\n");
            GameObject root = new GameObject(RuinsRoot);
            var groups = new Dictionary<string, Transform>();
            var counts = new Dictionary<string, int>();
            var rejected = new Dictionary<string, int>();
            int added = 0, inside = 0;
            float minimumClearance = float.MaxValue;
            try
            {
                foreach (Candidate site in RuinCandidates())
                {
                    int limit = site.district == "Exploration Area" ? 5 : site.district == "Outside House Area" ? 3 : 4;
                    if (counts.TryGetValue(site.district, out int count) && count >= limit) continue;
                    if (!groups.TryGetValue(site.district, out Transform district))
                    {
                        district = new GameObject(site.district).transform;
                        district.SetParent(root.transform, false);
                        groups.Add(site.district, district);
                    }
                    Vector2 point = site.point;
                    if (site.usesRoad)
                    {
                        if (site.spline >= container.Splines.Count) continue;
                        var spline = container.Splines[site.spline];
                        Vector3 p = container.transform.TransformPoint((Vector3)spline.EvaluatePosition(site.t));
                        Vector3 a = container.transform.TransformPoint((Vector3)spline.EvaluatePosition(Mathf.Max(0, site.t - .002f)));
                        Vector3 b = container.transform.TransformPoint((Vector3)spline.EvaluatePosition(Mathf.Min(1, site.t + .002f)));
                        Vector2 tangent = new Vector2(b.x - a.x, b.z - a.z).normalized;
                        point = new Vector2(p.x, p.z) + new Vector2(-tangent.y, tangent.x) * site.side * site.offset;
                    }
                    RoadSegment near = NearestRoad(point, roads);
                    Vector2 forward = (Closest(point, near.a, near.b) - point).normalized;
                    int variant = added % sources.Length;
                    var wrapper = new GameObject("Ruin " + (added + 1).ToString("D2") + " - " + RuinSources[variant].Substring(3));
                    wrapper.transform.SetParent(district, false);
                    var copy = UnityEngine.Object.Instantiate(sources[variant], wrapper.transform);
                    copy.name = "Existing Ruin Meshes";
                    copy.transform.localPosition = Vector3.zero;
                    copy.transform.localRotation = Quaternion.identity;
                    copy.transform.localScale = Vector3.one;
                    Bounds originalBounds = CombinedBounds(copy);
                    copy.transform.position -= new Vector3(originalBounds.center.x, originalBounds.min.y, originalBounds.center.z);
                    float entranceYaw = new[] { 90f, 270f, 180f, 180f }[variant];
                    wrapper.transform.rotation = Quaternion.LookRotation(new Vector3(forward.x, 0, forward.y)) * Quaternion.Euler(0, -entranceYaw, 0);
                    wrapper.transform.localScale = Vector3.one * new[] { .9f, 1f, .85f, .9f }[variant];
                    wrapper.transform.position = new Vector3(point.x, 0, point.y);
                    Bounds footprint = CombinedBounds(wrapper);
                    string reason = RuinSiteIssue(footprint, roads, occupied, trees, areas, out float top, out float clearance);
                    if (reason != null)
                    {
                        rejected[reason] = rejected.TryGetValue(reason, out int n) ? n + 1 : 1;
                        UnityEngine.Object.DestroyImmediate(wrapper);
                        continue;
                    }
                    // Sink the shallow foundation slightly into the highest ground sample.
                    wrapper.transform.position += Vector3.up * (top - footprint.min.y - .08f);
                    footprint = CombinedBounds(wrapper);
                    foreach (Renderer renderer in wrapper.GetComponentsInChildren<Renderer>())
                        if (renderer.sharedMaterials.Any(m => m == null || m.shader == null || !m.shader.isSupported ||
                            !m.shader.name.StartsWith("Universal Render Pipeline/")))
                            throw new InvalidOperationException("Unsupported material on " + wrapper.name);
                    if (wrapper.GetComponentsInChildren<Collider>().Length == 0)
                        throw new InvalidOperationException("Missing ruin collision.");
                    occupied.Add(footprint);
                    bool inArea = areas.Any(a => InsideArea(a, point));
                    if (inArea) inside++;
                    counts[site.district] = count + 1;
                    added++;
                    minimumClearance = Mathf.Min(minimumClearance, clearance);
                    report.AppendLine(wrapper.name + " | " + site.district + " | " + footprint.center + " | size=" + footprint.size +
                        " | area=" + (inArea ? "inside" : "outside") + " | road clearance=" + clearance.ToString("F2") + "m");
                }
                if (added < 10 || inside < 2 || added - inside < 2 || counts.Count < 4)
                    throw new InvalidOperationException("Insufficient valid sites: " + added + "; area inside=" + inside + "; districts=" + counts.Count);
                foreach (var original in originalMatrices)
                    if (original.Key == null || original.Key.localToWorldMatrix != original.Value)
                        throw new InvalidOperationException("An existing object changed during placement.");
                foreach (var pair in counts) report.AppendLine("DISTRICT " + pair.Key + ": " + pair.Value);
                foreach (var pair in rejected) report.AppendLine("REJECTED " + pair.Key + ": " + pair.Value);
                report.AppendLine("PASS: " + added + " ruins; area inside=" + inside + "; outside=" + (added - inside) +
                    "; minimum conservative road clearance=" + minimumClearance.ToString("F2") + "m; original transforms preserved; URP materials and mesh colliders present.");
                Undo.RegisterCreatedObjectUndo(root, "Add roadside ruined buildings");
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the ruins.");
                File.WriteAllText("Tools/RoadsideBuildings/ruins-validation.txt", report.ToString());
                FrameRuins(false);
                Debug.Log("Added " + added + " ruined buildings. Tools/RoadsideBuildings/ruins-validation.txt");
            }
            catch (Exception exception)
            {
                UnityEngine.Object.DestroyImmediate(root);
                File.WriteAllText("Tools/RoadsideBuildings/ruins-failed.txt", report + "\n" + exception);
                throw;
            }
        }

        private static bool InsideArea(Renderer area, Vector2 point)
        {
            MeshFilter filter = area.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return ContainsXZ(area.bounds, point);
            Vector3 local = area.transform.InverseTransformPoint(new Vector3(point.x, area.bounds.center.y, point.y));
            Bounds bounds = filter.sharedMesh.bounds;
            return local.x >= bounds.min.x && local.x <= bounds.max.x && local.z >= bounds.min.z && local.z <= bounds.max.z;
        }

        private static string RuinSiteIssue(Bounds bounds, List<RoadSegment> roads, List<Bounds> occupied,
            Vector2[] trees, Renderer[] areas, out float highest, out float clearance)
        {
            highest = 0;
            Vector2 center = new Vector2(bounds.center.x, bounds.center.z);
            float radius = new Vector2(bounds.extents.x, bounds.extents.z).magnitude;
            clearance = roads.Min(r => Vector2.Distance(center, Closest(center, r.a, r.b)) - r.radius) - radius;
            if (clearance < 4f) return "road or junction too close";
            if (clearance > 125f) return "too far from road";
            if (NearBounds(bounds, occupied, 4f)) return "existing building or ruin";
            Bounds expanded = bounds; expanded.Expand(new Vector3(6f, 0, 6f));
            if (trees.Any(t => ContainsXZ(expanded, t))) return "tree in footprint";
            float lowest = float.MaxValue;
            highest = float.MinValue;
            foreach (float x in new[] { bounds.min.x, bounds.center.x, bounds.max.x })
            foreach (float z in new[] { bounds.min.z, bounds.center.z, bounds.max.z })
            {
                Vector2 point = new Vector2(x, z);
                float h = Ground(point);
                foreach (Renderer area in areas)
                    if (area.enabled && InsideArea(area, point)) h = Mathf.Max(h, area.bounds.center.y);
                highest = Mathf.Max(highest, h); lowest = Mathf.Min(lowest, h);
            }
            return highest - lowest > .95f ? "slope or area platform edge" : null;
        }

        private static IEnumerable<Candidate> RuinCandidates()
        {
            foreach (Vector2 p in new[] { new Vector2(142, 756), new Vector2(143, 801), new Vector2(266, 775),
                new Vector2(265, 690), new Vector2(270, 810), new Vector2(57, 772), new Vector2(350, 755), new Vector2(352, 810) })
                yield return new Candidate("Exploration Area", p.x, p.y);
            foreach (int road in new[] { 14, 16, 17, 25, 22, 24 })
            foreach (float t in new[] { .12f, .35f, .58f, .82f })
            foreach (float side in new[] { -1f, 1f })
                yield return new Candidate("Exploration Area", road, t, side, 32f);
            foreach (int road in new[] { 0, 1, 2, 15 })
            foreach (float t in new[] { .09f, .18f, .3f, .45f, .76f, .88f })
            foreach (float side in new[] { -1f, 1f })
                if (road != 2 || t >= .76f) yield return new Candidate("Main Junction", road, t, side, 42f);
            foreach (Vector2 p in new[] { new Vector2(660, 1835), new Vector2(704, 1882), new Vector2(676, 1816) })
                yield return new Candidate("Gunner Settlement", p.x, p.y);
            foreach (float t in new[] { .017f, .065f, .115f, .185f, .22f })
            foreach (float side in new[] { -1f, 1f })
                yield return new Candidate("Gunner Settlement", 5, t, side, 42f);
            foreach (Vector2 p in new[] { new Vector2(-330, -280), new Vector2(-290, -285), new Vector2(-258, -280),
                new Vector2(-295, -388), new Vector2(-380, -375), new Vector2(-220, -380), new Vector2(-410, -320) })
                yield return new Candidate("Outside House Area", p.x, p.y);
            foreach (float t in new[] { .59f, .61f, .63f, .65f, .67f, .69f })
            foreach (float side in new[] { -1f, 1f })
                yield return new Candidate("Outside House Area", 3, t, side, 42f);
        }

        private static void FrameRuins(bool close)
        {
            GameObject root = GameObject.Find(RuinsRoot);
            if (root == null || root.transform.childCount == 0 || SceneView.lastActiveSceneView == null) return;
            Transform target = root.transform.GetChild(0);
            if (close && target.childCount > 0) target = target.GetChild(Mathf.Min(1, target.childCount - 1));
            Bounds bounds = CombinedBounds(target.gameObject);
            Selection.activeGameObject = target.gameObject;
            SceneView.lastActiveSceneView.LookAt(bounds.center, Quaternion.Euler(42, -35, 0), bounds.size.magnitude * (close ? .8f : .65f));
            SceneView.RepaintAll();
        }
    }
}
