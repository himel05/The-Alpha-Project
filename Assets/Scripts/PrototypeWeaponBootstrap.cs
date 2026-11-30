using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    // Makes the prototype playable even before the editor has saved the upgraded scene.
    public static class PrototypeWeaponBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "Prototype") return;
            GameObject player = GameObject.Find("Player");
            if (player == null) return;

            FirstPersonController controller = player.GetComponent<FirstPersonController>();
            if (controller == null) return;
            if (player.GetComponent<PrototypeWeapon>() != null) return;

            Camera camera = player.GetComponentInChildren<Camera>(true);
            Transform visual = player.transform.Find("Character Visual");
            GameObject gunPrefab = Resources.Load<GameObject>("Gun");
            if (camera == null || visual == null || gunPrefab == null)
            {
                Debug.LogError("Prototype weapon could not find its camera, visual, or Gun resource.");
                return;
            }

            GameObject fpsGun = CreateGun(gunPrefab, camera.transform, "First Person Gun",
                new Vector3(0.22f, -0.22f, 0.40f));
            GameObject tpsGun = CreateGun(gunPrefab, visual, "Third Person Gun",
                new Vector3(0.28f, 1.25f, 0.35f));
            Transform fpsMuzzle = CreateMuzzle(fpsGun.transform);
            Transform tpsMuzzle = CreateMuzzle(tpsGun.transform);

            player.AddComponent<PrototypeWeapon>().Configure(
                camera, controller, fpsGun, tpsGun, fpsMuzzle, tpsMuzzle);
            CreateTargets();
        }

        private static GameObject CreateGun(GameObject prefab, Transform parent, string name, Vector3 position)
        {
            GameObject model = Object.Instantiate(prefab, parent);
            model.name = name;
            model.transform.localPosition = position;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader != null)
            {
                Material dark = new Material(shader);
                dark.color = new Color(0.14f, 0.16f, 0.17f);
                Material steel = new Material(shader);
                steel.color = new Color(0.36f, 0.39f, 0.40f);
                Material accent = new Material(shader);
                accent.color = new Color(0.47f, 0.35f, 0.19f);
                foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
                    renderer.sharedMaterial = renderer.name.Contains("Cylinder") ? steel
                        : renderer.name == "Cube (1)" ? accent : dark;
            }

            foreach (Transform child in model.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = 2;
            return model;
        }

        private static Transform CreateMuzzle(Transform gun)
        {
            GameObject point = new GameObject("Muzzle");
            point.transform.SetParent(gun, false);
            point.transform.localPosition = new Vector3(0f, 0f, 0.70f);
            return point.transform;
        }

        private static void CreateTargets()
        {
            if (GameObject.Find("Shooting Targets") != null) return;
            GameObject group = new GameObject("Shooting Targets");
            Material material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.color = new Color(0.9f, 0.28f, 0.10f);
            AddTarget(group.transform, "Target Left", new Vector3(-5f, 1f, -1f), material);
            AddTarget(group.transform, "Target Center", new Vector3(0f, 1f, 2f), material);
            AddTarget(group.transform, "Target Right", new Vector3(5f, 1f, -1f), material);
        }

        private static void AddTarget(Transform parent, string name, Vector3 position, Material material)
        {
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
