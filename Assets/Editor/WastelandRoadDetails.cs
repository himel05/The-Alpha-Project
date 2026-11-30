using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Splines;

namespace AlphaProject.Editor
{
    public static partial class RoadsideBuildings
    {
        private static int AddAssetSidewalks(Transform parent, SplineRoadNetwork network, SplineContainer container)
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(StylePrefabs[0]);
            Mesh mesh = source.GetComponent<MeshFilter>().sharedMesh;
            Material[] sourceMaterials = source.GetComponent<MeshRenderer>().sharedMaterials;
            int[][] sourceTriangles = { mesh.GetTriangles(0), mesh.GetTriangles(1) };
            Vector3[] points = mesh.vertices;
            // This road module contains pavements on both banks. Reuse one bank;
            // moving both outside a spline would leave a road-sized gap between them.
            float roadEdge = mesh.GetTriangles(2).Max(i => points[i].x);
            var oneBank = new[] { new List<int>(), new List<int>() };
            for (int sub = 0; sub < 2; sub++)
                for (int i = 0; i < sourceTriangles[sub].Length; i += 3)
                {
                    int a = sourceTriangles[sub][i], b = sourceTriangles[sub][i + 1], c = sourceTriangles[sub][i + 2];
                    if (Mathf.Min(points[a].x, points[b].x, points[c].x) < roadEdge - .05f) continue;
                    oneBank[sub].Add(a); oneBank[sub].Add(b); oneBank[sub].Add(c);
                }
            if (oneBank.All(bank => bank.Count >= 3)) sourceTriangles = oneBank.Select(bank => bank.ToArray()).ToArray();
            int[] indices = sourceTriangles.SelectMany(a => a).Distinct().ToArray();
            Vector2[] sourceUV = mesh.uv;
            var remap = indices.Select((value, i) => new { value, i }).ToDictionary(p => p.value, p => p.i);
            Bounds sourceBounds = new Bounds(points[indices[0]], Vector3.zero);
            foreach (int index in indices) sourceBounds.Encapsulate(points[index]);
            var vertices = new List<Vector3>(); var uv = new List<Vector2>();
            var triangles = new[] { new List<int>(), new List<int>() };
            List<RoadSegment> roads = RoadSegments(network, container);
            var buildings = VillageBuildings().Select(b => CombinedBounds(b.gameObject)).ToArray();
            var settings = new SerializedObject(network);
            var widths = settings.FindProperty("splineWidths");
            int modules = 0;
            var sidewalkRoutes = new List<int> { 8, 9, 10, 12, 14, 16, 17, 22, 24, 25 };
            for (int i = 26; i < container.Splines.Count; i++) sidewalkRoutes.Add(i);
            foreach (int roadIndex in sidewalkRoutes)
            {
                if (roadIndex >= container.Splines.Count) continue;
                Spline spline = container.Splines[roadIndex];
                float length = spline.GetLength();
                float width = roadIndex < widths.arraySize ? widths.GetArrayElementAtIndex(roadIndex).floatValue : 9f;
                float moduleLength = sourceBounds.size.z;
                for (float distance = 9; distance + moduleLength < length - 9; distance += moduleLength)
                foreach (float side in new[] { -1f, 1f })
                {
                    // Occasional missing lengths break up the abandoned pavement.
                    if ((int)(distance / moduleLength) % 13 == 5) continue;
                    Vector3 middle = RoadPoint(container, roadIndex, (distance + moduleLength * .5f) / length, out Vector3 right);
                    middle += right * side * (width * .5f + .15f + sourceBounds.size.x * .5f);
                    Vector2 p = new Vector2(middle.x, middle.z);
                    if (roads.Any(r => Vector2.Distance(p, Closest(p, r.a, r.b)) - r.radius < sourceBounds.size.x * .46f)) continue;
                    // Test the whole module, not just its midpoint: a corner can protrude
                    // into an angled junction even when the centre clears the other road.
                    var fitted = new List<Vector3>();
                    bool clear = true;
                    foreach (int index in indices)
                    {
                        Vector3 v = points[index];
                        float t = (distance + v.z - sourceBounds.min.z) / length;
                        Vector3 pos = RoadPoint(container, roadIndex, t, out right);
                        pos += right * side * (width * .5f + .15f + v.x - sourceBounds.min.x);
                        pos.y = Ground(new Vector2(pos.x, pos.z)) + .18f + v.y - sourceBounds.min.y;
                        fitted.Add(pos);
                        Vector2 vertexPoint = new Vector2(pos.x, pos.z);
                        if (roads.Any(r => Vector2.Distance(vertexPoint, Closest(vertexPoint, r.a, r.b)) - r.radius < .08f)) clear = false;
                        if (buildings.Any(b => DistanceToBoundsXZ(pos, b) < .4f)) clear = false;
                    }
                    if (!clear) continue;
                    int start = vertices.Count;
                    vertices.AddRange(fitted);
                    foreach (int index in indices) uv.Add(sourceUV[index]);
                    for (int sub = 0; sub < 2; sub++)
                    for (int i = 0; i < sourceTriangles[sub].Length; i += 3)
                    {
                        triangles[sub].Add(start + remap[sourceTriangles[sub][i]]);
                        triangles[sub].Add(start + remap[sourceTriangles[sub][i + (side > 0 ? 1 : 2)]]);
                        triangles[sub].Add(start + remap[sourceTriangles[sub][i + (side > 0 ? 2 : 1)]]);
                    }
                    modules++;
                }
            }
            if (vertices.Count == 0) throw new InvalidOperationException("No valid asset sidewalk modules.");
            var combined = new Mesh { name = "Imported broken sidewalks", indexFormat = IndexFormat.UInt32 };
            combined.SetVertices(vertices); combined.SetUVs(0, uv); combined.subMeshCount = 2;
            for (int i = 0; i < 2; i++) combined.SetTriangles(triangles[i], i);
            combined.RecalculateNormals(); combined.RecalculateTangents(); combined.RecalculateBounds();
            SaveStyleMesh(parent, "Imported broken sidewalks", combined,
                sourceMaterials.Take(2).Select(m => StyleMaterial(m, "OldPavement", new Color(.68f, .65f, .56f))).ToArray(), true);
            return modules;
        }

        private static Vector3 RoadPoint(SplineContainer container, int index, float t, out Vector3 right)
        {
            t = Mathf.Clamp01(t);
            Spline spline = container.Splines[index];
            Vector3 point = container.transform.TransformPoint((Vector3)spline.EvaluatePosition(t));
            Vector3 a = container.transform.TransformPoint((Vector3)spline.EvaluatePosition(Mathf.Max(0, t - .0005f)));
            Vector3 b = container.transform.TransformPoint((Vector3)spline.EvaluatePosition(Mathf.Min(1, t + .0005f)));
            Vector3 direction = b - a; direction.y = 0;
            right = Vector3.Cross(Vector3.up, direction).normalized;
            return point;
        }

        private static void AddStreetDetails(Transform parent, SplineRoadNetwork network, SplineContainer container,
            List<Transform> buildings, StringBuilder report)
        {
            var occupied = buildings.Select(b => CombinedBounds(b.gameObject)).ToList();
            var roads = RoadSegments(network, container);
            var widths = new SerializedObject(network).FindProperty("splineWidths");
            int lamps = 0, poles = 0, signs = 0, vehicles = 0, fences = 0;
            foreach (int road in new[] { 14, 16, 17, 25, 22, 24, 0, 5 })
            {
                float length = container.Splines[road].GetLength();
                float width = road < widths.arraySize ? widths.GetArrayElementAtIndex(road).floatValue : 9f;
                int index = 0;
                for (float distance = 25; distance < Mathf.Min(length - 20, road == 5 ? 340 : 330); distance += 48)
                {
                    Vector3 point = RoadPoint(container, road, distance / length, out Vector3 right);
                    float side = index++ % 2 == 0 ? 1f : -1f;
                    point += right * side * (width * .5f + 3.5f);
                    Vector2 p = new Vector2(point.x, point.z);
                    if (roads.Any(r => Vector2.Distance(p, Closest(p, r.a, r.b)) - r.radius < 2f)) continue;
                    if (occupied.Any(b => ContainsXZ(b, p))) continue;
                    bool pole = road == 0 || road == 5;
                    MakeStreetProp(parent, StylePrefabs[pole ? 2 : 1], (pole ? "Weathered power pole " : "Abandoned street lamp ") + index + " road " + road,
                        point, Quaternion.LookRotation(-right * side), pole ? 1.1f : 1.45f, "RustedStreet", new Color(.62f, .58f, .49f));
                    if (pole) poles++; else lamps++;
                }
                Vector3 sign = RoadPoint(container, road, Mathf.Min(.12f, 15f / length), out Vector3 signRight);
                sign += signRight * (width * .5f + 4f);
                Vector2 signPoint = new Vector2(sign.x, sign.z);
                if (!occupied.Any(b => ContainsXZ(b, signPoint)) && !roads.Any(r => Vector2.Distance(signPoint, Closest(signPoint, r.a, r.b)) - r.radius < 2f))
                {
                    MakeStreetProp(parent, StylePrefabs[3], "Faded road sign " + road, sign, Quaternion.LookRotation(-signRight), 1.2f,
                        "FadedSigns", new Color(.72f, .66f, .54f));
                    signs++;
                }
            }
            for (int i = 0; i < buildings.Count; i += 4)
            {
                Bounds bounds = CombinedBounds(buildings[i].gameObject);
                Vector2 center = new Vector2(bounds.center.x, bounds.center.z);
                RoadSegment road = NearestRoad(center, roads);
                Vector2 toward = (Closest(center, road.a, road.b) - center).normalized;
                float reach = Mathf.Abs(toward.x) * bounds.extents.x + Mathf.Abs(toward.y) * bounds.extents.z + 5.5f;
                Vector2 point = center + toward * reach;
                var footprint = new Bounds(new Vector3(point.x, 0, point.y), new Vector3(8, 4, 8));
                if (NearBounds(footprint, occupied, 2f) || roads.Any(r => Vector2.Distance(point, Closest(point, r.a, r.b)) - r.radius < 5f)) continue;
                Vector2 tangent = (road.b - road.a).normalized;
                var car = MakeStreetProp(parent, StylePrefabs[vehicles % 2 == 0 ? 4 : 5], "Abandoned vehicle " + (vehicles + 1),
                    new Vector3(point.x, 0, point.y), Quaternion.LookRotation(new Vector3(tangent.x, 0, tangent.y)) * Quaternion.Euler(0, vehicles % 2 == 0 ? 13 : -18, 3),
                    1.2f, "RustedVehicle", new Color(.53f, .39f, .27f));
                occupied.Add(CombinedBounds(car)); vehicles++;
            }
            foreach (Transform ruin in buildings.Where(b => b.name.StartsWith("Ruin ")).Take(8))
            {
                Bounds bounds = CombinedBounds(ruin.gameObject);
                Vector3 position = new Vector3(bounds.max.x + 3f, 0, bounds.center.z);
                Vector2 point = new Vector2(position.x, position.z);
                var footprint = new Bounds(position, new Vector3(5, 3, 3));
                if (NearBounds(footprint, occupied, 1f) || roads.Any(r => Vector2.Distance(point, Closest(point, r.a, r.b)) - r.radius < 5f)) continue;
                var fence = MakeStreetProp(parent, StylePrefabs[6], "Old concrete boundary " + (fences + 1), position, Quaternion.Euler(0, 90, 0), 1.2f,
                    "WeatheredConcrete", new Color(.64f, .62f, .53f));
                occupied.Add(CombinedBounds(fence)); fences++;
            }
            report.AppendLine("Street assets: lamps=" + lamps + "; power poles=" + poles + "; signs=" + signs + "; abandoned vehicles=" + vehicles + "; concrete boundaries=" + fences);
        }

        private static GameObject MakeStreetProp(Transform parent, string path, string name, Vector3 position, Quaternion rotation,
            float scale, string materialLabel, Color tint)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (source == null) throw new InvalidOperationException("Missing street asset: " + path);
            var wrapper = new GameObject(name); wrapper.transform.SetParent(parent, false);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(source, wrapper.transform);
            model.transform.localPosition = Vector3.zero;
            Bounds initial = CombinedBounds(model);
            model.transform.position -= new Vector3(initial.center.x, initial.min.y, initial.center.z);
            wrapper.transform.localScale = Vector3.one * scale;
            wrapper.transform.rotation = rotation;
            wrapper.transform.position = position;
            Bounds bounds = CombinedBounds(wrapper);
            wrapper.transform.position += Vector3.up * (Ground(new Vector2(position.x, position.z)) - bounds.min.y + .02f);
            foreach (Renderer renderer in wrapper.GetComponentsInChildren<Renderer>())
            {
                renderer.sharedMaterials = renderer.sharedMaterials.Select(m => StyleMaterial(m, materialLabel, tint)).ToArray();
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
            foreach (Behaviour behaviour in model.GetComponentsInChildren<Behaviour>()) behaviour.enabled = false;
            foreach (Rigidbody body in model.GetComponentsInChildren<Rigidbody>()) body.isKinematic = true;
            if (materialLabel == "RustedVehicle" && model.GetComponentsInChildren<Collider>().Length == 0)
            {
                var collider = wrapper.AddComponent<BoxCollider>();
                bounds = CombinedBounds(wrapper);
                collider.center = wrapper.transform.InverseTransformPoint(bounds.center);
                collider.size = bounds.size / scale;
            }
            PrefabUtility.RecordPrefabInstancePropertyModifications(model.transform);
            return wrapper;
        }
    }
}
