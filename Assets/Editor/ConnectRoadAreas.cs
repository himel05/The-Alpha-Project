using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace AlphaProject.Editor
{
    public static class ConnectRoadAreas
    {
        private const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
        private const float RoadClearance = 0.18f;
        private const float EntranceGap = 2f;
        private const float KnotSpacing = 15f;

        private enum Edge { East, West, North, South }

        [MenuItem("Alpha Project/Roads/Connect Roads to Areas")]
        public static void Connect()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                throw new InvalidOperationException("Open ExplorationBlockout before connecting its roads.");

            SplineRoadNetwork network = UnityEngine.Object.FindFirstObjectByType<SplineRoadNetwork>();
            if (network == null) throw new InvalidOperationException("The spline road network is missing.");
            SplineContainer container = network.GetComponent<SplineContainer>();
            int originalCount = container.Splines.Count;
            if (originalCount != 4 && originalCount != 9)
                throw new InvalidOperationException("Expected the four original splines or the nine connected splines.");
            const int sourceRoadCount = 4;

            Renderer exploration = Area("exploration area");
            Renderer outsideHouse = Area("out side house area");
            Renderer gunner = Area("gunner settlement area");
            Renderer main = Area("main settlement area");

            Vector3 explorationFront = Front(exploration, Edge.East);
            Vector3 outsideFront = Front(outsideHouse, Edge.North);
            Vector3 gunnerFront = Front(gunner, Edge.South);
            Vector3 gunnerWestFront = Front(gunner, Edge.West);
            Vector3 mainFront = Front(main, Edge.West);

            Vector3 explorationStart = End(container, 0, false);
            Vector3 outsideStart = End(container, 3, false);
            Vector3 gunnerStart = End(container, 1, false);
            Vector3 gunnerWestStart = End(container, 3, true);
            Vector3 mainStart = End(container, 0, true);

            var newSplines = new List<Spline>();
            for (int i = 0; i < sourceRoadCount; i++)
                newSplines.Add(container.Splines[i]);
            newSplines.Add(Path(container.transform, explorationStart, explorationFront));
            newSplines.Add(Path(container.transform, outsideStart, outsideFront));
            newSplines.Add(Path(container.transform, gunnerStart, gunnerFront));
            newSplines.Add(Path(container.transform, gunnerWestStart, gunnerWestFront));
            newSplines.Add(Path(container.transform, mainStart, mainFront));

            var settings = new SerializedObject(network);
            SerializedProperty widths = settings.FindProperty("splineWidths");
            SerializedProperty repeats = settings.FindProperty("splineTextureRepeatMeters");
            float defaultWidth = settings.FindProperty("roadWidth").floatValue;
            float defaultRepeat = settings.FindProperty("textureRepeatMeters").floatValue;
            float[] originalWidths = OriginalValues(widths, defaultWidth, sourceRoadCount);
            float[] originalRepeats = OriginalValues(repeats, defaultRepeat, sourceRoadCount);

            Undo.RecordObject(container, "Connect roads to areas");
            Undo.RecordObject(network, "Connect roads to areas");
            container.Splines = newSplines;
            SetValues(widths, originalWidths, new[] { 10f, 9f, 13f, 9f, 9f });
            SetValues(repeats, originalRepeats, new[] { 5f, 5f, 5f, 5f, 5f });
            settings.ApplyModifiedProperties();
            EditorUtility.SetDirty(container);
            EditorUtility.SetDirty(network);
            network.Rebuild();

            MeshFilter filter = network.GetComponent<MeshFilter>();
            MeshCollider collider = network.GetComponent<MeshCollider>();
            if (filter.sharedMesh == null || filter.sharedMesh.vertexCount == 0 ||
                collider.sharedMesh != filter.sharedMesh)
                throw new InvalidOperationException("Road mesh or collision was not rebuilt.");

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("Connected roads to exploration, outside house, gunner settlement, and main settlement areas.");
        }

        private static Renderer Area(string name)
        {
            GameObject area = GameObject.Find(name);
            Renderer renderer = area != null ? area.GetComponent<Renderer>() : null;
            if (renderer == null) throw new InvalidOperationException("Area is missing: " + name);
            return renderer;
        }

        private static Vector3 End(SplineContainer container, int index, bool atStart)
        {
            return container.transform.TransformPoint((Vector3)container.Splines[index]
                .EvaluatePosition(atStart ? 0f : 1f));
        }

        private static Vector3 Front(Renderer area, Edge edge)
        {
            MeshFilter filter = area.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                throw new InvalidOperationException("Area surface mesh is missing: " + area.name);

            Bounds bounds = filter.sharedMesh.bounds;
            Vector3 local = bounds.center;
            Vector3 outward;
            switch (edge)
            {
                case Edge.East: local.x = bounds.max.x; outward = area.transform.right; break;
                case Edge.West: local.x = bounds.min.x; outward = -area.transform.right; break;
                case Edge.North: local.z = bounds.max.z; outward = area.transform.forward; break;
                default: local.z = bounds.min.z; outward = -area.transform.forward; break;
            }
            Vector3 edgePoint = area.transform.TransformPoint(local);
            Vector3 point = edgePoint + outward.normalized * EntranceGap;
            point.y = Mathf.Max(SurfaceY(point), edgePoint.y + RoadClearance);
            return point;
        }

        private static float SurfaceY(Vector3 point)
        {
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                Vector3 origin = terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                if (point.x < origin.x || point.x > origin.x + size.x ||
                    point.z < origin.z || point.z > origin.z + size.z) continue;
                return terrain.SampleHeight(point) + origin.y + RoadClearance;
            }
            return point.y + RoadClearance;
        }

        private static Spline Path(Transform roadTransform, params Vector3[] route)
        {
            var knots = new List<float3>();
            for (int segment = 0; segment < route.Length - 1; segment++)
            {
                Vector3 from = route[segment];
                Vector3 to = route[segment + 1];
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(
                    new Vector2(from.x, from.z), new Vector2(to.x, to.z)) / KnotSpacing));
                for (int i = segment == 0 ? 0 : 1; i <= steps; i++)
                {
                    Vector3 point = Vector3.Lerp(from, to, (float)i / steps);
                    if (!(segment == 0 && i == 0) && !(segment == route.Length - 2 && i == steps))
                        point.y = SurfaceY(point);
                    Vector3 local = roadTransform.InverseTransformPoint(point);
                    knots.Add(new float3(local.x, local.y, local.z));
                }
            }
            return SplineFactory.CreateCatmullRom(knots);
        }

        private static float[] OriginalValues(SerializedProperty values, float fallback, int count)
        {
            var result = new float[count];
            for (int i = 0; i < result.Length; i++)
                result[i] = values.arraySize > i ? values.GetArrayElementAtIndex(i).floatValue : fallback;
            return result;
        }

        private static void SetValues(SerializedProperty values, float[] original, float[] added)
        {
            values.arraySize = original.Length + added.Length;
            for (int i = 0; i < original.Length; i++)
                values.GetArrayElementAtIndex(i).floatValue = original[i];
            for (int i = 0; i < added.Length; i++)
                values.GetArrayElementAtIndex(original.Length + i).floatValue = added[i];
        }
    }
}
