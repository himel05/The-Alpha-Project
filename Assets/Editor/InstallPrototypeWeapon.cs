using AlphaProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject.Editor
{
    public static class InstallPrototypeWeapon
    {
        private const string ScenePath = "Assets/Scenes/Prototype.unity";
        private const string GunPath = "Assets/Weapons/UnityURPSampleGun/Resources/Gun.prefab";
        private const string MaterialFolder = "Assets/Weapons/UnityURPSampleGun";

        [InitializeOnLoadMethod]
        private static void AfterScriptsReload()
        {
            EditorApplication.delayCall += InstallOnCurrentScene;
        }

        [MenuItem("Alpha Project/Install Prototype Weapon")]
        public static void InstallOnCurrentScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != ScenePath)
                return;

            GameObject player = GameObject.Find("Player");
            if (player == null)
                return;
            if (player.GetComponent<PrototypeWeapon>() != null)
                return;

            FirstPersonController controller = player.GetComponent<FirstPersonController>();
            Camera camera = player.GetComponentInChildren<Camera>(true);
            Transform visual = player.transform.Find("Character Visual");
            GameObject gunPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(GunPath);
            if (controller == null || camera == null || visual == null || gunPrefab == null)
            {
                Debug.LogError("Prototype weapon setup needs the existing Player, camera, character visual, and Unity URP sample gun.");
                return;
            }

            EditorUtility.SetDirty(controller);
            PrepareGunMaterials();

            GameObject fpsGun = FindOrCreateGun(camera.transform, "First Person Gun",
                new Vector3(0.22f, -0.22f, 0.40f), gunPrefab);
            GameObject tpsGun = FindOrCreateGun(visual, "Third Person Gun",
                new Vector3(0.28f, 1.25f, 0.35f), gunPrefab);
            Transform fpsMuzzle = FindOrCreateMuzzle(fpsGun.transform);
            Transform tpsMuzzle = FindOrCreateMuzzle(tpsGun.transform);
            SetLayerRecursively(fpsGun, 2);
            SetLayerRecursively(tpsGun, 2);

            PrototypeWeapon weapon = player.GetComponent<PrototypeWeapon>();
            if (weapon == null)
                weapon = player.AddComponent<PrototypeWeapon>();
            weapon.Configure(camera, controller, fpsGun, tpsGun, fpsMuzzle, tpsMuzzle);
            EditorUtility.SetDirty(weapon);

            AddShootingTargets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("Prototype weapon installed: 5 m TPS camera, Unity URP gun, hitscan shooting, and targets.");
        }

        public static void InstallForBatchVerification()
        {
            EditorSceneManager.OpenScene(ScenePath);
            InstallOnCurrentScene();
        }

        private static void PrepareGunMaterials()
        {
            Material dark = GetMaterial("Gun Dark", new Color(0.14f, 0.16f, 0.17f));
            Material steel = GetMaterial("Gun Steel", new Color(0.36f, 0.39f, 0.40f));
            Material accent = GetMaterial("Gun Accent", new Color(0.47f, 0.35f, 0.19f));

            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(GunPath);
            bool changed = false;
            foreach (Renderer renderer in prefabRoot.GetComponentsInChildren<Renderer>(true))
            {
                Material selected = renderer.name.Contains("Cylinder") ? steel
                    : renderer.name == "Cube (1)" ? accent : dark;
                if (renderer.sharedMaterial != selected)
                {
                    renderer.sharedMaterial = selected;
                    changed = true;
                }
            }
            if (changed)
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, GunPath);
            PrefabUtility.UnloadPrefabContents(prefabRoot);
        }

        private static Material GetMaterial(string name, Color color)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            material = new Material(shader != null ? shader : Shader.Find("Standard"));
            material.color = color;
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static GameObject FindOrCreateGun(Transform parent, string name,
            Vector3 localPosition, GameObject prefab)
        {
            Transform existing = parent.Find(name);
            if (existing != null) return existing.gameObject;

            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            model.name = name;
            model.transform.localPosition = localPosition;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;
            return model;
        }

        private static Transform FindOrCreateMuzzle(Transform gun)
        {
            Transform muzzle = gun.Find("Muzzle");
            if (muzzle != null) return muzzle;
            GameObject point = new GameObject("Muzzle");
            point.transform.SetParent(gun, false);
            point.transform.localPosition = new Vector3(0f, 0f, 0.70f);
            return point.transform;
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = layer;
        }

        private static void AddShootingTargets()
        {
            GameObject group = GameObject.Find("Shooting Targets");
            if (group == null) group = new GameObject("Shooting Targets");
            Material material = GetMaterial("Target Orange", new Color(0.9f, 0.28f, 0.10f));
            CreateTarget(group.transform, "Target Left", new Vector3(-5f, 1f, -1f), material);
            CreateTarget(group.transform, "Target Center", new Vector3(0f, 1f, 2f), material);
            CreateTarget(group.transform, "Target Right", new Vector3(5f, 1f, -1f), material);
        }

        private static void CreateTarget(Transform parent, string name, Vector3 position, Material material)
        {
            if (parent.Find(name) != null) return;
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            target.name = name;
            target.transform.SetParent(parent, false);
            target.transform.localPosition = position;
            target.transform.localScale = new Vector3(0.9f, 1.8f, 0.35f);
            target.GetComponent<Renderer>().sharedMaterial = material;
            target.AddComponent<PrototypeTarget>();
        }
    }
}
