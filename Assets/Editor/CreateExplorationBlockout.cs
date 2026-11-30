using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject.Editor
{
    public static class CreateExplorationBlockout
    {
        private const string SourceScene = "Assets/Scenes/Prototype.unity";
        private const string DestinationScene = "Assets/Scenes/ExplorationBlockout.unity";
        private const string MaterialFolder = "Assets/PrototypeMaterials";

        [MenuItem("Alpha Project/Create Exploration Blockout")]
        public static void Create()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Build();
        }

        // Run in an isolated Unity project when the user's editor is already open.
        public static void CreateForBatch()
        {
            Build();
        }

        private static void Build()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(DestinationScene) != null)
            {
                EditorUtility.DisplayDialog("Exploration map already exists",
                    "ExplorationBlockout.unity is already present. Open that scene to keep editing it.", "OK");
                return;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScene) == null)
            {
                Debug.LogError("Prototype scene is missing: " + SourceScene);
                return;
            }

            if (!AssetDatabase.CopyAsset(SourceScene, DestinationScene))
            {
                Debug.LogError("Could not copy prototype scene to " + DestinationScene);
                return;
            }

            Scene scene = EditorSceneManager.OpenScene(DestinationScene);
            GameObject oldMap = GameObject.Find("Blockout Map");
            GameObject player = GameObject.Find("Player");
            GameObject targets = GameObject.Find("Shooting Targets");
            if (oldMap == null || player == null || targets == null)
            {
                Debug.LogError("Copied scene is missing its map, player, or shooting targets.");
                return;
            }

            // Keep the original test arena in the scene as an inactive reference.
            oldMap.SetActive(false);
            oldMap.name = "Original Test Arena (inactive)";

            Material ground = Mat("Exploration Ground", new Color(0.34f, 0.40f, 0.32f));
            Material road = Mat("Cracked Road", new Color(0.25f, 0.28f, 0.28f));
            Material baseFloor = Mat("Settlement Floor", new Color(0.48f, 0.44f, 0.36f));
            Material baseWall = Mat("Settlement Wall", new Color(0.36f, 0.38f, 0.35f));
            Material ruinFloor = Mat("Ruin Floor Blockout", new Color(0.43f, 0.40f, 0.35f));
            Material ruinWall = Mat("Ruin Wall Blockout", new Color(0.48f, 0.45f, 0.40f));
            Material salvage = Mat("Salvage Blockout", new Color(0.42f, 0.31f, 0.22f));
            Material cover = Mat("Cover Blockout", new Color(0.26f, 0.34f, 0.34f));
            Material boundary = Mat("Boundary Blockout", new Color(0.22f, 0.27f, 0.25f));

            GameObject map = new GameObject("Exploration Map");
            Transform terrainGroup = Group(map.transform, "01 Ground and Roads");
            Transform baseGroup = Group(map.transform, "02 Settlement");
            Transform ruinGroup = Group(map.transform, "03 Ruins");
            Transform salvageGroup = Group(map.transform, "04 Optional Salvage Stop");
            Transform boundaryGroup = Group(map.transform, "05 World Boundary");

            Box(terrainGroup, "Ground 140 x 150", new Vector3(0f, -0.5f, 0f),
                new Vector3(140f, 1f, 150f), ground);
            Box(terrainGroup, "Main Road", new Vector3(0f, 0.015f, -7f),
                new Vector3(8f, 0.03f, 76f), road);
            Box(terrainGroup, "Salvage Spur", new Vector3(17f, 0.018f, -8f),
                new Vector3(34f, 0.035f, 7f), road);
            Box(terrainGroup, "Roadside Marker Left", new Vector3(-5.5f, 0.65f, -8f),
                new Vector3(0.25f, 1.3f, 0.25f), cover);
            Box(terrainGroup, "Roadside Marker Right", new Vector3(5.5f, 0.65f, -8f),
                new Vector3(0.25f, 1.3f, 0.25f), cover);

            // Settlement at the south end. The north wall has a wide opening onto the road.
            Box(baseGroup, "Settlement Pad", new Vector3(0f, 0.04f, -54f),
                new Vector3(30f, 0.08f, 24f), baseFloor);
            Box(baseGroup, "South Wall", new Vector3(0f, 1.25f, -66f),
                new Vector3(30f, 2.5f, 0.7f), baseWall);
            Box(baseGroup, "West Wall", new Vector3(-15f, 1.25f, -54f),
                new Vector3(0.7f, 2.5f, 24f), baseWall);
            Box(baseGroup, "East Wall", new Vector3(15f, 1.25f, -54f),
                new Vector3(0.7f, 2.5f, 24f), baseWall);
            Box(baseGroup, "North Wall Left", new Vector3(-11f, 1.25f, -42f),
                new Vector3(8f, 2.5f, 0.7f), baseWall);
            Box(baseGroup, "North Wall Right", new Vector3(11f, 1.25f, -42f),
                new Vector3(8f, 2.5f, 0.7f), baseWall);
            Box(baseGroup, "Storage Platform", new Vector3(-8f, 0.25f, -56f),
                new Vector3(8f, 0.5f, 6f), cover);
            Box(baseGroup, "Storage Crate A", new Vector3(-9f, 1.0f, -56f),
                new Vector3(1.5f, 1f, 1.5f), salvage);
            Box(baseGroup, "Storage Crate B", new Vector3(-6.7f, 1.0f, -57f),
                new Vector3(1.5f, 1f, 1.5f), salvage);
            Box(baseGroup, "Future Garage Pad", new Vector3(8f, 0.095f, -56f),
                new Vector3(10f, 0.11f, 12f), road);
            Box(baseGroup, "Garage Frame Left", new Vector3(3.2f, 1.6f, -60f),
                new Vector3(0.5f, 3.2f, 0.5f), baseWall);
            Box(baseGroup, "Garage Frame Right", new Vector3(12.8f, 1.6f, -60f),
                new Vector3(0.5f, 3.2f, 0.5f), baseWall);
            Box(baseGroup, "Garage Frame Top", new Vector3(8f, 3.2f, -60f),
                new Vector3(10f, 0.5f, 0.5f), baseWall);

            // Ruined buildings frame an open combat courtyard at the north end.
            Box(ruinGroup, "Ruin Courtyard", new Vector3(0f, 0.04f, 38f),
                new Vector3(42f, 0.08f, 38f), ruinFloor);
            Box(ruinGroup, "West Building Floor", new Vector3(-15f, 0.09f, 38f),
                new Vector3(12f, 0.1f, 22f), ruinWall);
            Box(ruinGroup, "West Outer Wall", new Vector3(-21f, 2.5f, 38f),
                new Vector3(0.8f, 5f, 22f), ruinWall);
            Box(ruinGroup, "West Rear Wall", new Vector3(-15f, 2.1f, 49f),
                new Vector3(12f, 4.2f, 0.8f), ruinWall);
            Box(ruinGroup, "West Front Wall Fragment", new Vector3(-18f, 1.7f, 27f),
                new Vector3(5f, 3.4f, 0.8f), ruinWall);
            Box(ruinGroup, "West Interior Wall", new Vector3(-10f, 1.4f, 37f),
                new Vector3(0.8f, 2.8f, 8f), ruinWall);
            Box(ruinGroup, "East Building Floor", new Vector3(15f, 0.09f, 39f),
                new Vector3(12f, 0.1f, 24f), ruinWall);
            Box(ruinGroup, "East Outer Wall", new Vector3(21f, 2.1f, 39f),
                new Vector3(0.8f, 4.2f, 24f), ruinWall);
            Box(ruinGroup, "East Rear Wall Fragment", new Vector3(17f, 2.5f, 51f),
                new Vector3(8f, 5f, 0.8f), ruinWall);
            Box(ruinGroup, "East Front Wall Fragment", new Vector3(15f, 1.5f, 27f),
                new Vector3(12f, 3f, 0.8f), ruinWall);
            Box(ruinGroup, "East Interior Wall", new Vector3(9f, 1.9f, 41f),
                new Vector3(0.8f, 3.8f, 9f), ruinWall);
            Box(ruinGroup, "Courtyard Cover Left", new Vector3(-5.5f, 0.8f, 34f),
                new Vector3(3f, 1.6f, 1.2f), cover);
            Box(ruinGroup, "Courtyard Cover Right", new Vector3(5.5f, 0.8f, 38f),
                new Vector3(3f, 1.6f, 1.2f), cover);
            Box(ruinGroup, "Collapsed Wall A", new Vector3(-8f, 0.45f, 52f),
                new Vector3(5f, 0.9f, 1.5f), ruinWall, 13f);
            Box(ruinGroup, "Collapsed Wall B", new Vector3(7f, 0.45f, 53f),
                new Vector3(4f, 0.9f, 1.4f), ruinWall, -18f);

            // A short side trip that can later host collectible materials.
            Box(salvageGroup, "Salvage Yard Pad", new Vector3(36f, 0.04f, -8f),
                new Vector3(24f, 0.08f, 22f), baseFloor);
            Box(salvageGroup, "Back Fence", new Vector3(36f, 1.2f, 3f),
                new Vector3(24f, 2.4f, 0.5f), cover);
            Box(salvageGroup, "East Fence", new Vector3(48f, 1.2f, -8f),
                new Vector3(0.5f, 2.4f, 22f), cover);
            Box(salvageGroup, "Shelter Post Left", new Vector3(30f, 1.75f, -14f),
                new Vector3(0.5f, 3.5f, 0.5f), cover);
            Box(salvageGroup, "Shelter Post Right", new Vector3(43f, 1.75f, -14f),
                new Vector3(0.5f, 3.5f, 0.5f), cover);
            Box(salvageGroup, "Shelter Roof", new Vector3(36.5f, 3.6f, -14f),
                new Vector3(14f, 0.4f, 7f), cover);
            Box(salvageGroup, "Scrap Stack A", new Vector3(32f, 0.9f, -6f),
                new Vector3(3.5f, 1.8f, 2f), salvage, 12f);
            Box(salvageGroup, "Scrap Stack B", new Vector3(40f, 0.65f, -5f),
                new Vector3(2f, 1.3f, 3f), salvage, -18f);
            Box(salvageGroup, "Cargo Crate", new Vector3(43f, 0.9f, -11f),
                new Vector3(2f, 1.8f, 2f), salvage);

            // Low perimeter barriers keep the test area finite without covering the view.
            Box(boundaryGroup, "North Boundary", new Vector3(0f, 0.7f, 75f),
                new Vector3(140f, 1.4f, 1f), boundary);
            Box(boundaryGroup, "South Boundary", new Vector3(0f, 0.7f, -75f),
                new Vector3(140f, 1.4f, 1f), boundary);
            Box(boundaryGroup, "East Boundary", new Vector3(70f, 0.7f, 0f),
                new Vector3(1f, 1.4f, 150f), boundary);
            Box(boundaryGroup, "West Boundary", new Vector3(-70f, 0.7f, 0f),
                new Vector3(1f, 1.4f, 150f), boundary);

            player.transform.position = new Vector3(0f, 0.1f, -55f);
            targets.transform.position = new Vector3(0f, 0f, 43f);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(DestinationScene, true),
                new EditorBuildSettingsScene(SourceScene, true),
                new EditorBuildSettingsScene("Assets/Scenes/SampleScene.unity", true)
            };
            AssetDatabase.SaveAssets();
            Debug.Log("Exploration blockout created: settlement, main road, ruins, and salvage stop.");
        }

        private static Transform Group(Transform parent, string name)
        {
            GameObject group = new GameObject(name);
            group.transform.SetParent(parent, false);
            return group.transform;
        }

        private static Material Mat(string name, Color color)
        {
            if (!AssetDatabase.IsValidFolder(MaterialFolder))
                AssetDatabase.CreateFolder("Assets", "PrototypeMaterials");
            string path = MaterialFolder + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            material = new Material(shader != null ? shader : Shader.Find("Standard"));
            material.color = color;
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static void Box(Transform parent, string name, Vector3 position, Vector3 size,
            Material material, float yaw = 0f)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            box.transform.localScale = size;
            box.GetComponent<Renderer>().sharedMaterial = material;
        }
    }
}
