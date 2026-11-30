using System;
using System.IO;
using System.Text;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace AlphaProject.Editor
{
    public static class SplineRoadTools
    {
        private const string DemoScene = "Assets/Scenes/SplineRoadDemo.unity";
        private const string AsphaltMaterial = "Assets/Environment/SmallRuinedDistrict/Materials/Old Asphalt.mat";
        private const string Request = "Temp/SplineRoadDemo.request";

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            EditorApplication.update += ProcessRequest;
        }

        private static void ProcessRequest()
        {
            if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode) return;
            string command;
            try { command = File.ReadAllText(Request).Trim(); File.Delete(Request); }
            catch (IOException) { return; }
            try
            {
                if (command == "create") CreateDemoScene();
                else if (command == "verify") VerifyDemoScene();
            }
            catch (Exception exception)
            {
                Directory.CreateDirectory("Tools/SplineRoad");
                File.WriteAllText("Tools/SplineRoad/error.txt", exception.ToString());
                Debug.LogException(exception);
            }
        }

        [MenuItem("Alpha Project/Roads/Add Spline Road Network")]
        public static void AddRoadNetwork()
        {
            GameObject road = new GameObject("Spline Road Network");
            Undo.RegisterCreatedObjectUndo(road, "Add spline road network");
            if (SceneView.lastActiveSceneView != null)
                road.transform.position = SceneView.lastActiveSceneView.pivot;

            SplineContainer container = Undo.AddComponent<SplineContainer>(road);
            container.Spline = SplineFactory.CreateLinear(new[]
            {
                new float3(0f, 0f, -10f),
                new float3(0f, 0f, 10f)
            });
            road.AddComponent<MeshFilter>();
            MeshRenderer renderer = road.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(AsphaltMaterial);
            road.AddComponent<MeshCollider>();
            road.AddComponent<SplineRoadNetwork>().Rebuild();
            Selection.activeGameObject = road;
            EditorSceneManager.MarkSceneDirty(road.scene);
        }

        [MenuItem("Alpha Project/Roads/Create Spline Road Demo Scene")]
        public static void CreateDemoScene()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(DemoScene) != null)
            {
                Debug.Log("SplineRoadDemo.unity already exists; existing scene was left intact.");
                return;
            }

            Scene previousScene = SceneManager.GetActiveScene();
            Scene demo = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(demo);
                CreateGround();
                CreateLighting();
                CreateCamera();

                GameObject road = new GameObject("Editable Spline Road Network");
                SplineContainer container = road.AddComponent<SplineContainer>();
                container.Splines = new[]
                {
                    SplineFactory.CreateCatmullRom(new[]
                    {
                        new float3(0f, 0.06f, 0f),
                        new float3(3f, 0.06f, 13f),
                        new float3(1f, 0.06f, 29f)
                    }),
                    SplineFactory.CreateCatmullRom(new[]
                    {
                        new float3(0f, 0.06f, 0f),
                        new float3(-10f, 0.06f, -5f),
                        new float3(-28f, 0.06f, -13f)
                    }),
                    SplineFactory.CreateCatmullRom(new[]
                    {
                        new float3(0f, 0.06f, 0f),
                        new float3(11f, 0.06f, -5f),
                        new float3(28f, 0.06f, -14f)
                    })
                };
                road.AddComponent<MeshFilter>();
                MeshRenderer renderer = road.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(AsphaltMaterial);
                road.AddComponent<MeshCollider>();
                road.AddComponent<SplineRoadNetwork>().Rebuild();

                EditorSceneManager.SaveScene(demo, DemoScene);
                AssetDatabase.Refresh();
                Debug.Log("Created " + DemoScene + " with three editable roads and one junction.");
            }
            finally
            {
                if (previousScene.IsValid() && previousScene.isLoaded)
                    SceneManager.SetActiveScene(previousScene);
                EditorSceneManager.CloseScene(demo, true);
            }
        }

        [MenuItem("Alpha Project/Roads/Verify Spline Road Demo")]
        public static void VerifyDemoScene()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(DemoScene) == null)
                throw new FileNotFoundException("Create the spline road demo scene first", DemoScene);

            Scene demo = EditorSceneManager.OpenScene(DemoScene, OpenSceneMode.Additive);
            try
            {
                SplineRoadNetwork network = null;
                foreach (GameObject root in demo.GetRootGameObjects())
                {
                    network = root.GetComponent<SplineRoadNetwork>();
                    if (network != null) break;
                }
                if (network == null) throw new InvalidOperationException("Spline road network is missing.");
                var settings = new SerializedObject(network);
                SerializedProperty thicknessProperty = settings.FindProperty("roadThickness");
                if (thicknessProperty.floatValue < 0.01f)
                {
                    thicknessProperty.floatValue = 0.25f;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                network.Rebuild();

                SplineContainer container = network.GetComponent<SplineContainer>();
                Mesh mesh = network.GetComponent<MeshFilter>().sharedMesh;
                MeshCollider collider = network.GetComponent<MeshCollider>();
                MeshRenderer renderer = network.GetComponent<MeshRenderer>();
                if (container.Splines.Count != 3 || mesh == null || mesh.vertexCount < 20 ||
                    mesh.triangles.Length < 30 || collider.sharedMesh != mesh || renderer.sharedMaterial == null)
                    throw new InvalidOperationException("Road mesh, collider, material, or three sample splines are missing.");

                Vector3[] vertices = mesh.vertices;
                int[] triangles = mesh.triangles;
                int upwardTriangles = 0;
                int downwardTriangles = 0;
                int sideTriangles = 0;
                int degenerateTriangles = 0;
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    Vector3 a = vertices[triangles[i]];
                    Vector3 b = vertices[triangles[i + 1]];
                    Vector3 c = vertices[triangles[i + 2]];
                    Vector3 faceNormal = Vector3.Cross(b - a, c - a);
                    if (faceNormal.sqrMagnitude <= 0.0000001f) { degenerateTriangles++; continue; }
                    float up = faceNormal.normalized.y;
                    if (up > 0.8f) upwardTriangles++;
                    else if (up < -0.8f) downwardTriangles++;
                    else sideTriangles++;
                }
                if (upwardTriangles == 0 || downwardTriangles == 0 || sideTriangles == 0 || degenerateTriangles > 0)
                    throw new InvalidOperationException("The top, bottom, sides, or junction contain invalid triangles.");

                float thickness = thicknessProperty.floatValue;
                Vector3 junctionCenter = new Vector3(0f, 0.06f, 0f);
                bool hasJunctionTop = Array.Exists(vertices, v => Vector3.Distance(v, junctionCenter) < 0.001f);
                bool hasJunctionBottom = Array.Exists(vertices, v =>
                    Vector3.Distance(v, junctionCenter + Vector3.down * thickness) < 0.001f);
                if (!hasJunctionTop || !hasJunctionBottom || mesh.bounds.size.y < thickness - 0.001f)
                    throw new InvalidOperationException("The junction or the road depth was not generated.");
                if (!collider.Raycast(new Ray(new Vector3(0f, 5f, 0f), Vector3.down), out _, 10f))
                    throw new InvalidOperationException("The generated junction has no usable collision surface.");
                if (!collider.Raycast(new Ray(junctionCenter + Vector3.down * (thickness + 5f), Vector3.up), out _, 10f))
                    throw new InvalidOperationException("The road underside has no collision surface.");

                SerializedProperty colliderProperty = settings.FindProperty("generateCollider");
                colliderProperty.boolValue = false;
                settings.ApplyModifiedPropertiesWithoutUndo();
                network.Rebuild();
                if (collider.enabled || collider.sharedMesh != null)
                    throw new InvalidOperationException("Disabling the road collider did not take effect.");
                colliderProperty.boolValue = true;
                settings.ApplyModifiedPropertiesWithoutUndo();
                network.Rebuild();
                if (!collider.enabled || collider.sharedMesh != mesh)
                    throw new InvalidOperationException("Re-enabling the road collider did not take effect.");

                Directory.CreateDirectory("Tools/SplineRoad");
                var report = new StringBuilder();
                report.AppendLine("PASS: spline road demo");
                report.AppendLine("Splines: " + container.Splines.Count);
                report.AppendLine("Vertices: " + mesh.vertexCount);
                report.AppendLine("Triangles: " + triangles.Length / 3);
                report.AppendLine("Upward triangles: " + upwardTriangles);
                report.AppendLine("Downward triangles: " + downwardTriangles);
                report.AppendLine("Side triangles: " + sideTriangles);
                report.AppendLine("Road thickness: " + thickness);
                report.AppendLine("Junction center: " + junctionCenter);
                report.AppendLine("Collider raycast at junction and underside: hit");
                report.AppendLine("Collider toggle: pass");
                File.WriteAllText("Tools/SplineRoad/validation.txt", report.ToString());
                EditorSceneManager.SaveScene(demo, DemoScene);
                Debug.Log(report.ToString());
            }
            finally
            {
                EditorSceneManager.CloseScene(demo, true);
            }
        }

        private static void CreateGround()
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Ground";
            ground.transform.position = new Vector3(0f, -0.55f, 0f);
            ground.transform.localScale = new Vector3(70f, 1f, 80f);
            ground.GetComponent<Renderer>().sharedMaterial =
                AssetDatabase.LoadAssetAtPath<Material>("Assets/PrototypeMaterials/Ground.mat");
        }

        private static void CreateLighting()
        {
            GameObject lightObject = new GameObject("Directional Light");
            lightObject.transform.rotation = Quaternion.Euler(45f, -25f, 0f);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
        }

        private static void CreateCamera()
        {
            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.position = new Vector3(0f, 43f, -36f);
            cameraObject.transform.LookAt(new Vector3(0f, 0f, 2f));
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 55f;
            cameraObject.AddComponent<AudioListener>();
        }
    }
}
