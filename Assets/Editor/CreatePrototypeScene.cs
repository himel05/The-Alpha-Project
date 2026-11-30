using AlphaProject;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlphaProject.Editor
{
    public static class CreatePrototypeScene
    {
        private const string ScenePath = "Assets/Scenes/Prototype.unity";
        private const string MaterialFolder = "Assets/PrototypeMaterials";
        private const string SoldierModelPath = "Assets/Characters/UnitySoldier/Soldier.fbx";
        private const string IdleClipPath = "Assets/Characters/UnitySoldier/HumanoidIdle.anim";
        private const string SoldierControllerPath = "Assets/Characters/UnitySoldier/SoldierIdle.controller";

        [MenuItem("Alpha Project/Create Prototype Scene")]
        public static void Create()
        {
            if (!AssetDatabase.IsValidFolder(MaterialFolder))
                AssetDatabase.CreateFolder("Assets", "PrototypeMaterials");

            Material ground = GetMaterial("Ground", new Color(0.36f, 0.42f, 0.34f));
            Material wall = GetMaterial("Boundary", new Color(0.31f, 0.34f, 0.35f));
            Material basePad = GetMaterial("Base Pad", new Color(0.52f, 0.46f, 0.34f));
            Material ruins = GetMaterial("Ruins", new Color(0.46f, 0.40f, 0.34f));
            Material crates = GetMaterial("Crates", new Color(0.58f, 0.35f, 0.20f));
            Material soldierMaterial = GetMaterial("Unity Soldier", new Color(0.32f, 0.37f, 0.29f));

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject map = new GameObject("Blockout Map");

            // 48 x 32 metre arena. All visible blocks have colliders from CreatePrimitive.
            Box("Ground", new Vector3(0f, -0.5f, 0f), new Vector3(48f, 1f, 32f), ground, map.transform);
            Box("North Wall", new Vector3(0f, 1.5f, 16.5f), new Vector3(48f, 3f, 1f), wall, map.transform);
            Box("South Wall", new Vector3(0f, 1.5f, -16.5f), new Vector3(48f, 3f, 1f), wall, map.transform);
            Box("East Wall", new Vector3(24.5f, 1.5f, 0f), new Vector3(1f, 3f, 34f), wall, map.transform);
            Box("West Wall", new Vector3(-24.5f, 1.5f, 0f), new Vector3(1f, 3f, 34f), wall, map.transform);

            // Low, broad surfaces mark a starting base and a small ruin area.
            Box("Base Pad", new Vector3(0f, 0.05f, -10f), new Vector3(12f, 0.1f, 8f), basePad, map.transform);
            Box("Ruin Floor", new Vector3(0f, 0.05f, 8f), new Vector3(14f, 0.1f, 10f), ruins, map.transform);
            Box("Ruin Left", new Vector3(-7f, 1.1f, 8f), new Vector3(0.8f, 2.2f, 10f), ruins, map.transform);
            Box("Ruin Right", new Vector3(7f, 1.1f, 8f), new Vector3(0.8f, 2.2f, 10f), ruins, map.transform);
            Box("Ruin Back", new Vector3(0f, 1.1f, 13f), new Vector3(14f, 2.2f, 0.8f), ruins, map.transform);
            Box("Ruin Cover", new Vector3(-2f, 0.7f, 7f), new Vector3(3f, 1.4f, 1f), ruins, map.transform);

            Box("Crate A", new Vector3(-10f, 0.65f, -2f), new Vector3(1.3f, 1.3f, 1.3f), crates, map.transform);
            Box("Crate B", new Vector3(11f, 0.65f, 1f), new Vector3(1.3f, 1.3f, 1.3f), crates, map.transform);
            Box("Crate C", new Vector3(13f, 0.65f, -5f), new Vector3(1.3f, 1.3f, 1.3f), crates, map.transform);

            GameObject player = new GameObject("Player");
            player.transform.position = new Vector3(0f, 0.1f, -10f);
            player.layer = 2; // Ignore Raycast: the camera collision cast must skip the player.
            CharacterController collision = player.AddComponent<CharacterController>();
            collision.height = 1.8f;
            collision.radius = 0.35f;
            collision.center = new Vector3(0f, 0.9f, 0f);
            collision.stepOffset = 0.3f;

            GameObject pivot = new GameObject("Camera Pivot");
            pivot.transform.SetParent(player.transform, false);
            pivot.transform.localPosition = new Vector3(0f, 1.65f, 0f);

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetParent(pivot.transform, false);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 150f;
            cameraObject.AddComponent<AudioListener>();
            GameObject visual = CreateSoldierVisual(player.transform, soldierMaterial);
            player.AddComponent<FirstPersonController>().ConfigureView(pivot.transform, camera, visual);

            GameObject lightObject = new GameObject("Sun");
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            Light sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.4f;
            sun.shadows = LightShadows.Soft;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.58f, 0.63f, 0.68f);
            RenderSettings.ambientEquatorColor = new Color(0.40f, 0.42f, 0.41f);
            RenderSettings.ambientGroundColor = new Color(0.25f, 0.25f, 0.23f);

            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath);
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true),
                new EditorBuildSettingsScene("Assets/Scenes/SampleScene.unity", true)
            };
            AssetDatabase.SaveAssets();
            Debug.Log("Prototype scene created: " + ScenePath);
        }

        [MenuItem("Alpha Project/Add Third Person To Prototype")]
        public static void AddThirdPerson()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath);
            GameObject player = GameObject.Find("Player");
            if (player == null)
            {
                Debug.LogError("Prototype scene has no Player object.");
                return;
            }

            player.layer = 2;
            Camera camera = player.GetComponentInChildren<Camera>(true);
            FirstPersonController controller = player.GetComponent<FirstPersonController>();
            if (camera == null || controller == null)
            {
                Debug.LogError("Prototype Player needs its existing camera and controller.");
                return;
            }

            Transform pivot = player.transform.Find("Camera Pivot");
            if (pivot == null)
            {
                GameObject pivotObject = new GameObject("Camera Pivot");
                pivot = pivotObject.transform;
                pivot.SetParent(player.transform, false);
                pivot.localPosition = new Vector3(0f, 1.65f, 0f);
            }
            camera.transform.SetParent(pivot, false);
            camera.transform.localPosition = Vector3.zero;
            camera.transform.localRotation = Quaternion.identity;

            Transform existingVisual = player.transform.Find("Character Visual");
            GameObject visual = existingVisual != null
                ? existingVisual.gameObject
                : CreateSoldierVisual(player.transform,
                    GetMaterial("Unity Soldier", new Color(0.32f, 0.37f, 0.29f)));
            AttachAnimation(visual.transform.GetChild(0).gameObject);
            controller.ConfigureView(pivot, camera, visual);
            EditorUtility.SetDirty(controller);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("Third person camera and Unity Soldier added to Prototype.");
        }

        private static GameObject CreateSoldierVisual(Transform player, Material material)
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(SoldierModelPath);
            if (source == null)
                throw new System.InvalidOperationException("Missing Unity Soldier model: " + SoldierModelPath);

            GameObject visual = new GameObject("Character Visual");
            visual.transform.SetParent(player, false);
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(source, visual.transform);
            model.name = "Unity Soldier";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            foreach (Collider collider in model.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);

            Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                    materials[i] = material;
                renderer.sharedMaterials = materials;
            }

            if (renderers.Length > 0)
            {
                Bounds bounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    bounds.Encapsulate(renderers[i].bounds);
                if (bounds.size.y > 0.01f)
                {
                    model.transform.localScale = Vector3.one * (1.75f / bounds.size.y);
                    bounds = renderers[0].bounds;
                    for (int i = 1; i < renderers.Length; i++)
                        bounds.Encapsulate(renderers[i].bounds);
                    model.transform.position += Vector3.up * (player.position.y - bounds.min.y);
                }
            }
            AttachAnimation(model);
            return visual;
        }

        private static void AttachAnimation(GameObject model)
        {
            AnimationClip idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
            if (idle == null)
            {
                Debug.LogWarning("Unity Soldier idle animation is missing: " + IdleClipPath);
                return;
            }

            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(BuildSoldierAnimations.ControllerPath);
            if (controller == null)
                controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(SoldierControllerPath);
            if (controller == null)
                controller = AnimatorController.CreateAnimatorControllerAtPathWithClip(SoldierControllerPath, idle);

            Animator animator = model.GetComponent<Animator>();
            if (animator == null)
                animator = model.AddComponent<Animator>();
            Avatar avatar = AssetDatabase.LoadAssetAtPath<Avatar>(SoldierModelPath);
            if (avatar != null)
                animator.avatar = avatar;
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            EditorUtility.SetDirty(animator);
        }

        private static Material GetMaterial(string name, Color color)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                material = new Material(shader != null ? shader : Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, path);
            }
            material.color = color;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void Box(string name, Vector3 position, Vector3 size, Material material, Transform parent)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localScale = size;
            box.GetComponent<Renderer>().sharedMaterial = material;
        }
    }
}
