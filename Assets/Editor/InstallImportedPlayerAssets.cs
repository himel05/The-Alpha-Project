using System;
using System.IO;
using AlphaProject;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject.Editor
{
    public static class InstallImportedPlayerAssets
    {
        private const string CharacterPath =
            "Assets/Hot_Rod_OffRoad/Prefabs/Characters/Character_Mechanic.prefab";
        private const string AnimationPath =
            "Assets/Characters/UnitySoldier/SoldierLocomotion.controller";
        private const string RifleRoot = "Assets/Low Poly Weapons VOL.1/Prefabs/";
        private const string PistolPath =
            "Assets/Low Poly Pistol Weapon Pack 3/Prefabs/Weapons/Pistol_K.prefab";
        private const string UrpMaterialRoot = "Assets/PrototypeMaterials/ImportedURP";
        private const string AmmoVisualRoot = "Assets/PrototypePrefabs/Ammo";
        private const string SurvivalPrefabRoot = "Assets/Polygon-Lite Survival Collection/Prefabs/";
        private const string BulletPrefabRoot = "Assets/Low Poly Pistol Weapon Pack 3/Prefabs/Bullets/";
        private const string PickupVisualPath = "Assets/JeffamazedDev/HouseholdPropsPack/Prefabs/Decoration/Storeroom/CardboardBoxes/DEC_CardboardBox_CLOSED.prefab";
        private static readonly string[] ScenePaths =
            { "Assets/Scenes/ExplorationBlockout.unity", "Assets/Scenes/Prototype.unity" };

        [MenuItem("Alpha Project/Player/Install Imported Character and Guns")]
        public static void InstallAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before installing the imported models.");
            string returnScene = SceneManager.GetActiveScene().path;
            EditorSceneManager.SaveOpenScenes();
            Directory.CreateDirectory("Backups");
            Directory.CreateDirectory(UrpMaterialRoot);
            Directory.CreateDirectory(AmmoVisualRoot);
            AssetDatabase.Refresh();

            foreach (string path in ScenePaths)
            {
                if (!File.Exists(path)) throw new InvalidOperationException("Missing scene: " + path);
                File.Copy(path, "Backups/" + Path.GetFileNameWithoutExtension(path)
                    + ".before-imported-player-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")
                    + ".unity");
                Scene scene = EditorSceneManager.OpenScene(path);
                InstallInScene(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }

            AssetDatabase.SaveAssets();
            if (!string.IsNullOrEmpty(returnScene)) EditorSceneManager.OpenScene(returnScene);
            Debug.Log("Imported mechanic character and AK74, M4, Pistol K, M107 loadout installed in both player scenes.");
        }

        [MenuItem("Alpha Project/Player/Validate Imported Setup")]
        public static void Validate()
        {
            string returnScene = SceneManager.GetActiveScene().path;
            foreach (string path in ScenePaths)
            {
                Scene scene = EditorSceneManager.OpenScene(path);
                GameObject player = GameObject.Find("Player");
                if (player == null) throw new InvalidOperationException("Player missing: " + path);
                Transform visual = player.transform.Find("Character Visual/Character_Mechanic");
                Animator animator = visual != null ? visual.GetComponent<Animator>() : null;
                if (animator == null || animator.avatar == null || !animator.avatar.isHuman
                    || animator.runtimeAnimatorController == null)
                    throw new InvalidOperationException("Playable mechanic rig missing: " + path);
                if (player.GetComponent<PrototypeInventory>() == null
                    || player.GetComponent<PrototypeWeapon>() == null)
                    throw new InvalidOperationException("Inventory or weapon component missing: " + path);
                Transform camera = player.GetComponentInChildren<Camera>(true).transform;
                foreach (string gun in new[] { "AK74", "M4", "Pistol", "M107" })
                    if (camera.Find("First Person " + gun) == null
                        || player.transform.Find("Character Visual/Third Person " + gun) == null)
                        throw new InvalidOperationException("Weapon model missing: " + gun + " in " + path);
                foreach (string gun in new[] { "AK74", "M4", "M107" })
                {
                    Transform first = camera.Find("First Person " + gun);
                    Transform third = player.transform.Find("Character Visual/Third Person " + gun);
                    foreach (Transform model in new[] { first, third })
                    {
                        Transform muzzle = model.Find("Muzzle");
                        if (Quaternion.Angle(model.localRotation, Quaternion.Euler(0f, 180f, 0f)) > .5f
                            || muzzle == null || muzzle.localPosition.z >= 0f
                            || Vector3.Dot(-model.forward, model.parent.forward) < .99f)
                            throw new InvalidOperationException("Gun points backward: " +
                                model.name + " in " + path);
                    }
                }
                foreach (Transform model in new[] { camera.Find("First Person Pistol"),
                    player.transform.Find("Character Visual/Third Person Pistol") })
                {
                    Transform muzzle = model.Find("Muzzle");
                    if (Quaternion.Angle(model.localRotation, Quaternion.identity) > .5f
                        || muzzle == null || muzzle.localPosition.z <= 0f
                        || Vector3.Dot(model.forward, model.parent.forward) < .99f)
                        throw new InvalidOperationException("Pistol points backward: " + path);
                }
                Transform inventoryPickups = GameObject.Find("Inventory Pickups")?.transform;
                if (inventoryPickups == null)
                    throw new InvalidOperationException("Pickups missing: " + path);
                Transform weaponPickups = GameObject.Find("Weapon Pickups")?.transform;
                if (weaponPickups == null)
                    throw new InvalidOperationException("Weapon pickups missing: " + path);
                foreach (string gun in new[] { "AK74", "M4", "M107" })
                {
                    Transform pickup = weaponPickups.Find(gun + " Pickup");
                    WeaponPickup component = pickup != null ? pickup.GetComponent<WeaponPickup>() : null;
                    if (component == null || component.WeaponName != gun)
                        throw new InvalidOperationException("Weapon pickup missing: " + gun + " in " + path);
                }
                foreach (Transform group in new[] { inventoryPickups, weaponPickups })
                    foreach (Transform pickup in group)
                    {
                        Rigidbody body = pickup.GetComponent<Rigidbody>();
                        if (body == null || !body.useGravity || body.isKinematic
                            || pickup.GetComponent<Collider>() == null)
                            throw new InvalidOperationException("Pickup physics missing: " + pickup.name);
                    }
                foreach (string ammo in new[] { "Pistol Ammo", "Rifle Ammo", "Sniper Ammo" })
                    if (inventoryPickups.Find(ammo + " Pickup/Ammo Visual") == null)
                        throw new InvalidOperationException("Ammo model missing: " + ammo);
                Debug.Log("PASS pistol start, four gun models, inventory, and three weapon pickups: " + scene.path);
            }
            if (!string.IsNullOrEmpty(returnScene)) EditorSceneManager.OpenScene(returnScene);
        }

        [MenuItem("Alpha Project/Player/Fix Imported Gun Orientation")]
        public static void FixGunOrientation()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before fixing gun orientation.");
            string returnScene = SceneManager.GetActiveScene().path;
            EditorSceneManager.SaveOpenScenes();
            Directory.CreateDirectory("Backups");
            foreach (string path in ScenePaths)
            {
                if (!File.Exists(path)) throw new InvalidOperationException("Missing scene: " + path);
                File.Copy(path, "Backups/" + Path.GetFileNameWithoutExtension(path)
                    + ".before-gun-orientation-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")
                    + ".unity");
                Scene scene = EditorSceneManager.OpenScene(path);
                GameObject player = GameObject.Find("Player");
                if (player == null) throw new InvalidOperationException("Player missing: " + path);
                Camera camera = player.GetComponentInChildren<Camera>(true);
                Transform visual = player.transform.Find("Character Visual");
                if (camera == null || visual == null)
                    throw new InvalidOperationException("Player camera or visual missing: " + path);
                foreach (string name in new[] { "AK74", "M4", "M107" })
                {
                    CorrectExistingGun(camera.transform.Find("First Person " + name));
                    CorrectExistingGun(visual.Find("Third Person " + name));
                }
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log("Corrected rifle model and muzzle orientation: " + path);
            }
            if (!string.IsNullOrEmpty(returnScene)) EditorSceneManager.OpenScene(returnScene);
        }

        private static void CorrectExistingGun(Transform model)
        {
            if (model == null) throw new InvalidOperationException("Installed gun model is missing.");
            model.localRotation = Quaternion.Euler(0f, 180f, 0f);
            GetMuzzle(model.gameObject, true);
            EditorUtility.SetDirty(model);
        }

        private static void InstallInScene(Scene scene)
        {
            GameObject player = GameObject.Find("Player");
            if (player == null) throw new InvalidOperationException("Player is missing in " + scene.path);
            FirstPersonController controller = player.GetComponent<FirstPersonController>();
            PrototypeWeapon weapon = player.GetComponent<PrototypeWeapon>();
            Camera camera = player.GetComponentInChildren<Camera>(true);
            Transform visual = player.transform.Find("Character Visual");
            if (controller == null || weapon == null || camera == null || visual == null)
                throw new InvalidOperationException("Player components are incomplete in " + scene.path);

            GameObject characterPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterPath);
            AnimatorController animatorController = AssetDatabase.LoadAssetAtPath<AnimatorController>(AnimationPath);
            if (characterPrefab == null || animatorController == null)
                throw new InvalidOperationException("Imported character or locomotion controller is missing.");

            Transform oldCharacter = visual.Find("Unity Soldier");
            if (oldCharacter != null)
            {
                oldCharacter.name = "Legacy Unity Soldier (inactive)";
                oldCharacter.gameObject.SetActive(false);
            }

            Transform character = visual.Find("Character_Mechanic");
            if (character == null)
            {
                GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(characterPrefab, visual);
                instance.name = "Character_Mechanic";
                character = instance.transform;
                character.localPosition = Vector3.zero;
                character.localRotation = Quaternion.identity;
                character.localScale = Vector3.one;
                ConvertMaterials(instance);
                SetLayer(instance, 2);
            }
            Animator animator = character.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                throw new InvalidOperationException("Character_Mechanic needs a valid humanoid avatar.");
            animator.runtimeAnimatorController = animatorController;
            animator.applyRootMotion = false;
            EditorUtility.SetDirty(animator);
            controller.ConfigureView(player.transform.Find("Camera Pivot"), camera, visual.gameObject);
            EditorUtility.SetDirty(controller);

            PrototypeWeapon.WeaponSlot[] slots =
            {
                BuildSlot(camera.transform, visual, "AK74", RifleRoot + "AK74.prefab",
                    6f, 30, 1.7f, 25f, true),
                BuildSlot(camera.transform, visual, "M4", RifleRoot + "M4_8.prefab",
                    8f, 30, 1.5f, 22f, true),
                BuildSlot(camera.transform, visual, "Pistol", PistolPath,
                    4f, 15, 1.2f, 18f, false),
                BuildSlot(camera.transform, visual, "M107", RifleRoot + "M107.prefab",
                    1.1f, 10, 2.8f, 110f, true)
            };
            slots[3].reserveAmmo = PrototypeInventory.ItemType.SniperAmmo;
            slots[3].precisionFieldOfView = 20f;
            weapon.Configure(camera, controller, slots[0].firstPersonModel,
                slots[0].thirdPersonModel, slots[0].firstPersonMuzzle, slots[0].thirdPersonMuzzle);
            weapon.ConfigureLoadout(slots);
            EditorUtility.SetDirty(weapon);
            PrototypeInventory inventory = player.GetComponent<PrototypeInventory>();
            if (inventory == null) inventory = player.AddComponent<PrototypeInventory>();
            GameObject pistolAmmoVisual = PrepareAmmoVisualPrefab("PistolAmmo",
                SurvivalPrefabRoot + "SM_Chuck_Pistol_Box_9.19.prefab", .42f);
            GameObject rifleAmmoVisual = PrepareAmmoVisualPrefab("RifleAmmo",
                SurvivalPrefabRoot + "SM_Magazine_For_Special_Submachine_Gun.prefab", .48f);
            GameObject sniperAmmoVisual = PrepareAmmoVisualPrefab("SniperAmmo",
                BulletPrefabRoot + "Bullet_Pistol_E.prefab", .58f);
            inventory.ConfigureAmmoPickupVisuals(pistolAmmoVisual, rifleAmmoVisual, sniperAmmoVisual);
            EditorUtility.SetDirty(inventory);
            CreatePickups(player.transform, pistolAmmoVisual, rifleAmmoVisual, sniperAmmoVisual);
            InstallSurvivalSupplies.InstallInScene(scene, player.transform);
            CreateWeaponPickups(player.transform, scene.path);
        }

        private static GameObject PrepareAmmoVisualPrefab(string name, string sourcePath, float size)
        {
            string outputPath = AmmoVisualRoot + "/" + name + "Visual.prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(outputPath);
            if (existing != null) return existing;
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            if (source == null) throw new InvalidOperationException("Ammo prefab is missing: " + sourcePath);
            GameObject wrapper = new GameObject("Ammo Visual");
            try
            {
                GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(source, wrapper.transform);
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                foreach (Collider collider in model.GetComponentsInChildren<Collider>(true))
                    collider.enabled = false;
                ConvertMaterials(model);
                Bounds bounds = RendererBounds(model.transform);
                float longest = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                if (longest <= .001f)
                    throw new InvalidOperationException("Ammo model has no renderer: " + sourcePath);
                model.transform.localScale *= size / longest;
                bounds = RendererBounds(model.transform);
                model.transform.position += Vector3.up * (.02f - bounds.min.y);
                PrefabUtility.SaveAsPrefabAsset(wrapper, outputPath);
            }
            finally { UnityEngine.Object.DestroyImmediate(wrapper); }
            return AssetDatabase.LoadAssetAtPath<GameObject>(outputPath);
        }

        private static void CreateWeaponPickups(Transform player, string scenePath)
        {
            GameObject crate = AssetDatabase.LoadAssetAtPath<GameObject>(PickupVisualPath);
            if (crate == null) throw new InvalidOperationException("Pickup crate prefab is missing.");
            GameObject existing = GameObject.Find("Weapon Pickups");
            Transform group = existing != null ? existing.transform
                : new GameObject("Weapon Pickups").transform;
            bool exploration = scenePath.EndsWith("ExplorationBlockout.unity", StringComparison.Ordinal);
            CreateWeaponPickupIfMissing(group, crate, "AK74", RifleRoot + "AK74.prefab",
                PrototypeInventory.ItemType.RifleAmmo, 30,
                PickupPosition(player, exploration ? "main settlement" : null,
                    exploration ? new Vector3(12f, 0f, 8f) : new Vector3(-24f, 0f, 32f)));
            CreateWeaponPickupIfMissing(group, crate, "M4", RifleRoot + "M4_8.prefab",
                PrototypeInventory.ItemType.RifleAmmo, 30,
                PickupPosition(player, exploration ? "out side house" : null,
                    exploration ? new Vector3(10f, .34f, 9f) : new Vector3(32f, 0f, 42f)));
            CreateWeaponPickupIfMissing(group, crate, "M107", RifleRoot + "M107.prefab",
                PrototypeInventory.ItemType.SniperAmmo, 10,
                PickupPosition(player, exploration ? "gunner settlement area" : null,
                    exploration ? new Vector3(10f, 0f, -12f) : new Vector3(-36f, 0f, 58f)));
        }

        private static Vector3 PickupPosition(Transform player, string landmark, Vector3 offset)
        {
            GameObject anchor = landmark != null ? GameObject.Find(landmark) : null;
            Vector3 world = anchor != null ? anchor.transform.position + offset
                : player.TransformPoint(offset);
            world.y = GroundHeight(world, player.position.y - .1f) + offset.y + .06f;
            return world;
        }

        private static void CreateWeaponPickupIfMissing(Transform group, GameObject crate,
            string name, string modelPath,
            PrototypeInventory.ItemType ammo, int reserveRounds, Vector3 position)
        {
            Transform existing = group.Find(name + " Pickup");
            if (existing != null)
            {
                AlignWeaponVisual(existing, name);
                PickupPhysics.Ensure(existing.gameObject);
                return;
            }
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (prefab == null) throw new InvalidOperationException("Gun prefab is missing: " + modelPath);
            GameObject pickup = new GameObject(name + " Pickup");
            pickup.transform.SetParent(group, false);
            pickup.transform.position = position;
            pickup.AddComponent<WeaponPickup>().Configure(name, ammo, reserveRounds);
            GameObject baseVisual = (GameObject)PrefabUtility.InstantiatePrefab(crate, pickup.transform);
            baseVisual.name = "Crate Visual";
            baseVisual.transform.localPosition = Vector3.zero;
            baseVisual.transform.localScale = Vector3.one * .8f;
            ConvertMaterials(baseVisual);
            GameObject gunVisual = (GameObject)PrefabUtility.InstantiatePrefab(prefab, pickup.transform);
            gunVisual.name = name + " Visual";
            gunVisual.transform.localPosition = new Vector3(0f, .65f, 0f);
            gunVisual.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            gunVisual.transform.localScale = Vector3.one;
            foreach (Collider collider in gunVisual.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
            ConvertMaterials(gunVisual);
            AlignWeaponVisual(pickup.transform, name);
            PickupPhysics.Ensure(pickup);
        }

        private static void AlignWeaponVisual(Transform pickup, string name)
        {
            Transform crate = pickup.Find("Crate Visual");
            Transform gun = pickup.Find(name + " Visual");
            if (crate == null || gun == null) return;
            Bounds crateBounds = RendererBounds(crate);
            Bounds gunBounds = RendererBounds(gun);
            if (crateBounds.size == Vector3.zero || gunBounds.size == Vector3.zero) return;
            gun.position += Vector3.up * (crateBounds.max.y + .06f - gunBounds.min.y);
        }

        private static Bounds RendererBounds(Transform root)
        {
            Bounds result = new Bounds();
            bool found = false;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!found) { result = renderer.bounds; found = true; }
                else result.Encapsulate(renderer.bounds);
            }
            return result;
        }

        private static void CreatePickups(Transform player, GameObject pistolAmmoVisual,
            GameObject rifleAmmoVisual, GameObject sniperAmmoVisual)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PickupVisualPath);
            if (prefab == null) throw new InvalidOperationException("Pickup crate prefab is missing.");
            GameObject existing = GameObject.Find("Inventory Pickups");
            Transform group = existing != null ? existing.transform
                : new GameObject("Inventory Pickups").transform;
            CreatePickupIfMissing(group, player, rifleAmmoVisual, PrototypeInventory.ItemType.RifleAmmo,
                30, -1.5f, 3f);
            CreatePickupIfMissing(group, player, pistolAmmoVisual, PrototypeInventory.ItemType.PistolAmmo,
                15, 0f, 3.6f);
            CreatePickupIfMissing(group, player, prefab, PrototypeInventory.ItemType.Ration,
                2, 2.5f, 4f);
            CreatePickupIfMissing(group, player, sniperAmmoVisual, PrototypeInventory.ItemType.SniperAmmo,
                10, 3.8f, 4.6f);
        }

        private static void CreatePickupIfMissing(Transform group, Transform player,
            GameObject prefab, PrototypeInventory.ItemType item, int count, float x, float z)
        {
            Transform existing = group.Find(PrototypeInventory.DisplayName(item) + " Pickup");
            if (existing == null)
                existing = CreatePickup(group, player, prefab, item, count, x, z).transform;
            if (item == PrototypeInventory.ItemType.PistolAmmo
                || item == PrototypeInventory.ItemType.RifleAmmo
                || item == PrototypeInventory.ItemType.SniperAmmo)
            {
                Transform crate = existing.Find("Crate Visual");
                if (crate != null) UnityEngine.Object.DestroyImmediate(crate.gameObject);
                if (existing.Find("Ammo Visual") == null)
                {
                    GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(prefab, existing);
                    visual.name = "Ammo Visual";
                    visual.transform.localPosition = Vector3.zero;
                    visual.transform.localRotation = Quaternion.identity;
                }
            }
            PickupPhysics.Ensure(existing.gameObject);
        }

        private static GameObject CreatePickup(Transform group, Transform player, GameObject prefab,
            PrototypeInventory.ItemType item, int count, float x, float z)
        {
            GameObject pickup = new GameObject(PrototypeInventory.DisplayName(item) + " Pickup");
            pickup.transform.SetParent(group, false);
            Vector3 world = player.TransformPoint(new Vector3(x, 0f, z));
            world.y = GroundHeight(world, player.position.y - .1f) + .06f;
            pickup.transform.position = world;
            pickup.AddComponent<InventoryPickup>().Configure(item, count);
            if (item == PrototypeInventory.ItemType.Scrap || item == PrototypeInventory.ItemType.Ration)
            {
                GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(prefab, pickup.transform);
                visual.name = "Crate Visual";
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localScale = Vector3.one * .65f;
                ConvertMaterials(visual);
            }
            return pickup;
        }

        private static float GroundHeight(Vector3 position, float fallback)
        {
            foreach (Terrain terrain in UnityEngine.Object.FindObjectsByType<Terrain>())
            {
                Vector3 local = position - terrain.transform.position;
                if (local.x >= 0f && local.z >= 0f && local.x <= terrain.terrainData.size.x
                    && local.z <= terrain.terrainData.size.z)
                    return terrain.SampleHeight(position) + terrain.transform.position.y;
            }
            return fallback;
        }

        private static PrototypeWeapon.WeaponSlot BuildSlot(Transform camera, Transform visual,
            string name, string prefabPath, float rate, int capacity, float reload, float damage,
            bool twoHanded)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) throw new InvalidOperationException("Gun prefab is missing: " + prefabPath);
            Vector3 firstPosition = twoHanded
                ? new Vector3(.11f, -.08f, .42f) : new Vector3(.14f, -.12f, .42f);
            Vector3 thirdPosition = twoHanded
                ? new Vector3(.28f, 1.25f, .35f) : new Vector3(.27f, 1.22f, .35f);
            GameObject first = FindOrCreateGun(camera, "First Person " + name,
                prefab, firstPosition, twoHanded);
            GameObject third = FindOrCreateGun(visual, "Third Person " + name,
                prefab, thirdPosition, twoHanded);
            return new PrototypeWeapon.WeaponSlot
            {
                displayName = name,
                firstPersonModel = first,
                thirdPersonModel = third,
                firstPersonMuzzle = GetMuzzle(first, twoHanded),
                thirdPersonMuzzle = GetMuzzle(third, twoHanded),
                roundsPerSecond = rate,
                magazineSize = capacity,
                reloadSeconds = reload,
                damage = damage,
                twoHanded = twoHanded,
                reserveAmmo = twoHanded ? PrototypeInventory.ItemType.RifleAmmo
                    : PrototypeInventory.ItemType.PistolAmmo
            };
        }

        private static GameObject FindOrCreateGun(Transform parent, string name,
            GameObject prefab, Vector3 position, bool reverse)
        {
            Transform existing = parent.Find(name);
            if (existing != null)
            {
                existing.localPosition = position;
                existing.localRotation = reverse ? Quaternion.Euler(0f, 180f, 0f)
                    : Quaternion.identity;
                return existing.gameObject;
            }
            string legacyName = parent.GetComponent<Camera>() != null
                ? "First Person Gun" : "Third Person Gun";
            Transform legacy = parent.Find(legacyName);
            if (legacy != null)
            {
                legacy.name = "Legacy " + legacyName + " (inactive)";
                legacy.gameObject.SetActive(false);
            }
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            model.name = name;
            model.transform.localPosition = position;
            model.transform.localRotation = reverse ? Quaternion.Euler(0f, 180f, 0f)
                : Quaternion.identity;
            model.transform.localScale = Vector3.one;
            ConvertMaterials(model);
            SetLayer(model, 2);
            model.SetActive(false);
            return model;
        }

        private static Transform GetMuzzle(GameObject model, bool reverse)
        {
            Transform existing = model.transform.Find("Muzzle");
            float extremeZ = reverse ? -.3f : .3f;
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds bounds = filter.sharedMesh.bounds;
                for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                        new Vector3(x, y, z));
                    float localZ = model.transform.InverseTransformPoint(
                        filter.transform.TransformPoint(corner)).z;
                    extremeZ = reverse ? Mathf.Min(extremeZ, localZ)
                        : Mathf.Max(extremeZ, localZ);
                }
            }
            Transform point = existing;
            if (point == null)
            {
                point = new GameObject("Muzzle").transform;
                point.SetParent(model.transform, false);
                point.gameObject.layer = 2;
            }
            point.localPosition = new Vector3(0f, 0f, extremeZ + (reverse ? -.04f : .04f));
            EditorUtility.SetDirty(point);
            return point;
        }

        private static void SetLayer(GameObject root, int layer)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = layer;
        }

        private static void ConvertMaterials(GameObject root)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("URP Lit shader is missing.");
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material source = materials[i];
                    if (source == null || source.shader == shader) continue;
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long fileId);
                    string path = UrpMaterialRoot + "/" + guid + "_" + fileId + ".mat";
                    Material converted = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (converted == null)
                    {
                        converted = new Material(shader) { name = source.name + " URP" };
                        converted.SetColor("_BaseColor", source.HasProperty("_Color")
                            ? source.GetColor("_Color") : Color.white);
                        Texture texture = source.HasProperty("_MainTex")
                            ? source.GetTexture("_MainTex") : source.mainTexture;
                        if (texture != null) converted.SetTexture("_BaseMap", texture);
                        converted.SetFloat("_Smoothness", source.HasProperty("_Glossiness")
                            ? source.GetFloat("_Glossiness") : .1f);
                        AssetDatabase.CreateAsset(converted, path);
                    }
                    materials[i] = converted;
                }
                renderer.sharedMaterials = materials;
            }
        }
    }
}
