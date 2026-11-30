using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace AlphaProject.Editor
{
    public static class RoadSurfaceAudit
    {
        private const string ReportPath = "Tools/RoadTerrainAudit/latest.csv";
        private const float AlongStep = 3f;
        private const float AcrossStep = 1.5f;
        private const float MinimumVisibleClearance = 0.05f;

        [MenuItem("Alpha Project/Roads/Audit Road Surface")]
        public static void Run()
        {
            if (SceneManager.GetActiveScene().path != "Assets/Scenes/ExplorationBlockout.unity")
                throw new InvalidOperationException("Open ExplorationBlockout before auditing roads.");

            SplineRoadNetwork network = UnityEngine.Object.FindAnyObjectByType<SplineRoadNetwork>();
            if (network == null) throw new InvalidOperationException("Spline Road Network is missing.");
            SplineContainer container = network.GetComponent<SplineContainer>();
            MeshCollider collider = network.GetComponent<MeshCollider>();
            network.Rebuild();
            if (container == null || collider == null || collider.sharedMesh == null)
                throw new InvalidOperationException("Road mesh collider is missing.");

            var settings = new SerializedObject(network);
            SerializedProperty widths = settings.FindProperty("splineWidths");
            float defaultWidth = settings.FindProperty("roadWidth").floatValue;
            var report = new StringBuilder("spline,distance,across,x,z,terrainY,roadY,clearance,status\n");
            int count = 0;
            int buried = 0;
            int missing = 0;
            float worstClearance = float.PositiveInfinity;
            Vector3 worstPoint = Vector3.zero;
            var terrainTiles = Terrain.activeTerrains;

            for (int splineIndex = 0; splineIndex < container.Splines.Count; splineIndex++)
            {
                Spline spline = container.Splines[splineIndex];
                if (spline == null || spline.Count < 2 || spline.GetLength() < 0.01f) continue;
                float width = splineIndex < widths.arraySize && widths.GetArrayElementAtIndex(splineIndex).floatValue >= 0.1f
                    ? widths.GetArrayElementAtIndex(splineIndex).floatValue : defaultWidth;
                float length = spline.GetLength();
                int alongCount = Mathf.CeilToInt(length / AlongStep);
                int acrossCount = Mathf.Max(2, Mathf.CeilToInt(width * 0.9f / AcrossStep));
                for (int along = 0; along <= alongCount; along++)
                {
                    float distance = length * along / alongCount;
                    float t = (float)along / alongCount;
                    spline.Evaluate(t, out var position, out var tangent, out _);
                    Vector3 right = Vector3.Cross(Vector3.up, (Vector3)tangent).normalized;
                    if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
                    for (int across = 0; across <= acrossCount; across++)
                    {
                        float offset = Mathf.Lerp(-width * 0.45f, width * 0.45f, (float)across / acrossCount);
                        Vector3 point = container.transform.TransformPoint((Vector3)position + right * offset);
                        if (!TryTerrainHeight(point, terrainTiles, out float ground)) continue;
                        count++;
                        Ray ray = new Ray(new Vector3(point.x, ground + 1000f, point.z), Vector3.down);
                        bool hit = collider.Raycast(ray, out RaycastHit contact, 2000f);
                        float roadY = hit ? contact.point.y : float.NaN;
                        float clearance = hit ? roadY - ground : float.NaN;
                        string status = "ok";
                        if (!hit) { missing++; status = "missing"; }
                        else if (clearance < MinimumVisibleClearance) { buried++; status = "buried"; }
                        if (hit && clearance < worstClearance)
                        {
                            worstClearance = clearance;
                            worstPoint = point;
                        }
                        if (status == "ok") continue;
                        report.Append(splineIndex).Append(',').Append(F(distance)).Append(',').Append(F(offset)).Append(',')
                            .Append(F(point.x)).Append(',').Append(F(point.z)).Append(',').Append(F(ground)).Append(',')
                            .Append(hit ? F(roadY) : "").Append(',').Append(hit ? F(clearance) : "")
                            .Append(',').Append(status).Append('\n');
                    }
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log($"Road audit: {count} samples, {buried} buried, {missing} missing, " +
                $"worst clearance {worstClearance:F3} m. Report: {ReportPath}");
            if (worstClearance < MinimumVisibleClearance)
            {
                var probe = new StringBuilder($"Worst road point x={worstPoint.x:F2}, z={worstPoint.z:F2}:");
                for (int offset = -4; offset <= 4; offset++)
                {
                    Vector3 neighbor = worstPoint + Vector3.right * offset;
                    if (TryTerrainHeight(neighbor, terrainTiles, out float sample))
                        probe.Append($" x{offset:+0;-0;0}={sample:F2}");
                }
                foreach (Terrain terrain in terrainTiles)
                {
                    if (terrain == null || terrain.terrainData == null) continue;
                    Vector3 origin = terrain.GetPosition();
                    Vector3 size = terrain.terrainData.size;
                    if (worstPoint.x < origin.x - 4f || worstPoint.x > origin.x + size.x + 4f ||
                        worstPoint.z < origin.z || worstPoint.z > origin.z + size.z) continue;
                    probe.Append($" [tile {terrain.name} origin=({origin.x:F0},{origin.z:F0}) size=({size.x:F0},{size.z:F0})]");
                }
                Debug.Log(probe.ToString());
            }
        }

        private static bool TryTerrainHeight(Vector3 point, Terrain[] terrains, out float height)
        {
            foreach (Terrain terrain in terrains)
            {
                if (terrain == null || terrain.terrainData == null) continue;
                Vector3 origin = terrain.GetPosition();
                Vector3 size = terrain.terrainData.size;
                if (point.x < origin.x || point.x > origin.x + size.x ||
                    point.z < origin.z || point.z > origin.z + size.z) continue;
                height = origin.y + terrain.terrainData.GetInterpolatedHeight(
                    (point.x - origin.x) / size.x, (point.z - origin.z) / size.z);
                return true;
            }
            height = 0f;
            return false;
        }

        private static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);
    }
}
