using System;
using System.Collections.Generic;
using System.Linq;
using AlphaProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject.Editor
{
    public static class InstallSurvivalSupplies
    {
        private const string PrefabRoot = "Assets/Polygon-Lite Survival Collection/Prefabs/";
        private const string SupplyMaterialPath =
            "Assets/PrototypeMaterials/ImportedURP/e47e8f0bb92aaff4c93eedb0398a1c96_2100000.mat";
        private const float ScrapRespawnSeconds = 30f * 60f;
        private const float SettlementNoRespawnRadius = 120f;
        private static readonly string[] ScenePaths =
            { "Assets/Scenes/ExplorationBlockout.unity", "Assets/Scenes/Prototype.unity" };

        private struct SupplyPlacement
        {
            public string name;
            public GameObject prefab;
            public PrototypeInventory.ItemType item;
            public int quantity;
            public float seconds;
            public Vector3 position;
        }

        [MenuItem("Alpha Project/Inventory/Scatter Supplies In Structures")]
        public static void ScatterInStructures()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePaths[0] || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open ExplorationBlockout in Edit mode.");

            Transform district = GameObject.Find("06 Small Ruined District")?.transform;
            Transform map = GameObject.Find("Exploration Map")?.transform;
            Transform house = GameObject.Find("main house")?.transform;
            Transform pickups = GameObject.Find("Inventory Pickups")?.transform;
            if (district == null || map == null || house == null || pickups == null)
                throw new InvalidOperationException("A supply placement group is missing.");
            Material material = AssetDatabase.LoadAssetAtPath<Material>(SupplyMaterialPath);
            if (material == null) throw new InvalidOperationException("Survival URP material missing.");

            GameObject medical = Load("Medical_Kit");
            GameObject bandage = Load("Bandage");
            GameObject scrap01 = Load("SM_Scrap_Metal_01");
            GameObject scrap02 = Load("SM_Scrap_Metal_02");
            GameObject scrap03 = Load("SM_Scrap_Metal_03");
            GameObject woods02 = Load("SM_Woods_02");
            GameObject woods03 = Load("SM_Woods_03");

            Physics.SyncTransforms();
            var reserved = new List<Vector3>();
            var exploration = new List<SupplyPlacement>();
            var indoors = new List<SupplyPlacement>();

            Transform shop = RequireChild(district, "01 Ruined Corner Shop");
            Transform twoStorey = RequireChild(district, "02 Collapsed Two Storey House");
            Transform workshop = RequireChild(district, "03 Abandoned Workshop");
            Transform storehouse = RequireChild(district, "04 Ruined Northern Storehouse");

            AddBuilding(exploration, reserved, shop, 17f, 14f, "Shop Medical Kit",
                medical, PrototypeInventory.ItemType.Medkit, 1, 0f, -3f, -2f);
            AddBuilding(exploration, reserved, shop, 17f, 14f, "Shop Scrap 01",
                scrap01, PrototypeInventory.ItemType.Scrap, 5, 1.5f, 3f, -2f);
            AddBuilding(exploration, reserved, shop, 17f, 14f, "Shop Woods 03",
                woods03, PrototypeInventory.ItemType.Wood, 5, 1.5f, 0f, 3f);
            AddBuilding(exploration, reserved, shop, 17f, 14f, "Shop Bandage",
                bandage, PrototypeInventory.ItemType.Bandage, 1, 0f, -4f, 3f);

            AddBuilding(exploration, reserved, twoStorey, 16f, 18f, "Two Storey Bandage",
                bandage, PrototypeInventory.ItemType.Bandage, 1, 0f, -3f, -3f);
            AddBuilding(exploration, reserved, twoStorey, 16f, 18f, "Two Storey Scrap 02",
                scrap02, PrototypeInventory.ItemType.Scrap, 8, 1.5f, 3f, -3f);
            AddBuilding(exploration, reserved, twoStorey, 16f, 18f, "Two Storey Woods 02",
                woods02, PrototypeInventory.ItemType.Wood, 10, 1.5f, 0f, 4f);
            AddBuilding(exploration, reserved, twoStorey, 16f, 18f, "Two Storey Scrap 03",
                scrap03, PrototypeInventory.ItemType.Scrap, 10, 1.5f, 4f, 4f);

            AddBuilding(exploration, reserved, workshop, 19f, 18f, "Workshop Scrap 03",
                scrap03, PrototypeInventory.ItemType.Scrap, 10, 1.5f, -4f, -3f);
            AddBuilding(exploration, reserved, workshop, 19f, 18f, "Workshop Bandage",
                bandage, PrototypeInventory.ItemType.Bandage, 1, 0f, 4f, -3f);
            AddBuilding(exploration, reserved, workshop, 19f, 18f, "Workshop Woods 03",
                woods03, PrototypeInventory.ItemType.Wood, 5, 1.5f, 1f, 4f);

            AddBuilding(exploration, reserved, storehouse, 22f, 12f, "Storehouse Medical Kit",
                medical, PrototypeInventory.ItemType.Medkit, 1, 0f, -5f, -2f);
            AddBuilding(exploration, reserved, storehouse, 22f, 12f, "Storehouse Scrap 01",
                scrap01, PrototypeInventory.ItemType.Scrap, 5, 1.5f, 4f, -2f);
            AddBuilding(exploration, reserved, storehouse, 22f, 12f, "Storehouse Woods 02",
                woods02, PrototypeInventory.ItemType.Wood, 10, 1.5f, 0f, 3f);
            AddBuilding(exploration, reserved, storehouse, 22f, 12f, "Storehouse Woods 03",
                woods03, PrototypeInventory.ItemType.Wood, 5, 1.5f, -5f, 3f);

            Renderer explorationArea = RequireChild(map, "area").GetComponent<Renderer>();
            if (explorationArea == null)
                throw new InvalidOperationException("Exploration area boundary missing.");
            foreach (SupplyPlacement spec in exploration)
                if (!explorationArea.bounds.Contains(new Vector3(spec.position.x,
                    explorationArea.bounds.center.y, spec.position.z)))
                    throw new InvalidOperationException("Supply outside Exploration area: " + spec.name);

            AddHouse(indoors, reserved, house, "House Medical Kit", medical,
                PrototypeInventory.ItemType.Medkit, 1, 0f, -9f, 3f);
            AddHouse(indoors, reserved, house, "House Bandage A", bandage,
                PrototypeInventory.ItemType.Bandage, 1, 0f, -3f, 3f);
            AddHouse(indoors, reserved, house, "House Bandage B", bandage,
                PrototypeInventory.ItemType.Bandage, 1, 0f, 2f, 6f);
            AddHouse(indoors, reserved, house, "House Scrap 01", scrap01,
                PrototypeInventory.ItemType.Scrap, 5, 1.5f, 6f, 10f);
            AddHouse(indoors, reserved, house, "House Woods 03", woods03,
                PrototypeInventory.ItemType.Wood, 5, 1.5f, -1f, 8f);

            if (exploration.Count != 15 || indoors.Count != 5)
                throw new InvalidOperationException("Unexpected supply placement count.");
            Transform explorationGroup = EnsureGroup(pickups, "Exploration Structure Supplies");
            Transform houseGroup = EnsureGroup(pickups, "House Supplies");
            foreach (SupplyPlacement spec in exploration) PlaceWorld(explorationGroup, spec, material);
            foreach (SupplyPlacement spec in indoors) PlaceWorld(houseGroup, spec, material);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("Placed 15 supplies in Exploration structures and 5 inside the house.");
        }

        private static Transform RequireChild(Transform parent, string name)
        {
            Transform child = parent.Find(name);
            if (child == null) throw new InvalidOperationException("Missing structure: " + name);
            return child;
        }

        private static Transform EnsureGroup(Transform parent, string name)
        {
            Transform group = parent.Find(name);
            if (group == null)
            {
                group = new GameObject(name).transform;
                group.SetParent(parent, false);
            }
            return group;
        }

        private static void AddBuilding(List<SupplyPlacement> placements, List<Vector3> reserved,
            Transform building, float width, float depth, string name, GameObject prefab,
            PrototypeInventory.ItemType item, int quantity, float seconds, float x, float z)
        {
            Vector3 point = FindBuildingPoint(building, width, depth, new Vector2(x, z), reserved);
            AddSpec(placements, reserved, name, prefab, item, quantity, seconds, point);
        }

        private static Vector3 FindBuildingPoint(Transform building, float width, float depth,
            Vector2 preferred, List<Vector3> reserved)
        {
            for (int ring = 0; ring <= 4; ring++)
            for (int x = -ring; x <= ring; x++)
            for (int z = -ring; z <= ring; z++)
            {
                if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) != ring) continue;
                float localX = preferred.x + x * 1.35f;
                float localZ = preferred.y + z * 1.35f;
                if (Mathf.Abs(localX) > width * .5f - 2f ||
                    Mathf.Abs(localZ) > depth * .5f - 2f) continue;
                Vector3 point = building.TransformPoint(new Vector3(localX, .06f, localZ));
                if (IsClear(point, reserved)) return point;
            }
            throw new InvalidOperationException("No clear floor space in " + building.name);
        }

        private static void AddHouse(List<SupplyPlacement> placements, List<Vector3> reserved,
            Transform house, string name, GameObject prefab, PrototypeInventory.ItemType item,
            int quantity, float seconds, float x, float z)
        {
            Vector3 target = house.TransformPoint(new Vector3(x, 0f, z));
            Transform[] floors = house.Cast<Transform>().Where(t => t.name == "Basic Base")
                .OrderBy(t => (t.position - target).sqrMagnitude).ToArray();
            var diagnostics = new List<string>();
            foreach (Transform floor in floors)
            {
                Renderer renderer = floor.GetComponentInChildren<Renderer>();
                if (renderer == null) continue;
                Vector3 point = new Vector3(renderer.bounds.center.x,
                    renderer.bounds.max.y + .06f, renderer.bounds.center.z);
                bool roofed = house.Cast<Transform>().Where(t => t.name == "Basic Roof")
                    .Select(t => t.GetComponentInChildren<Renderer>())
                    .Any(r => r != null && r.bounds.Contains(new Vector3(
                        point.x, r.bounds.center.y, point.z)));
                if (!roofed || !IsClear(point, reserved))
                {
                    if (diagnostics.Count < 5)
                    {
                        Collider[] nearby = Physics.OverlapBox(point + Vector3.up * .75f,
                            new Vector3(.75f, .6f, .75f), Quaternion.identity, ~0,
                            QueryTriggerInteraction.Ignore);
                        diagnostics.Add(floor.name + " " + point + " roof=" + roofed +
                            " blockers=" + string.Join(",", nearby.Select(c => c.name)));
                    }
                    continue;
                }
                AddSpec(placements, reserved, name, prefab, item, quantity, seconds, point);
                return;
            }
            throw new InvalidOperationException("No clear indoor floor for " + name +
                "; candidates=" + floors.Length + "; " + string.Join("; ", diagnostics));
        }

        private static bool IsClear(Vector3 point, List<Vector3> reserved)
        {
            foreach (Vector3 other in reserved)
                if (Mathf.Abs(other.y - point.y) < 2f &&
                    Vector2.Distance(new Vector2(other.x, other.z),
                        new Vector2(point.x, point.z)) < 2.5f) return false;
            Collider[] blockers = Physics.OverlapBox(point + Vector3.up * .75f,
                new Vector3(.75f, .6f, .75f), Quaternion.identity, ~0,
                QueryTriggerInteraction.Ignore);
            foreach (Collider collider in blockers)
                if (collider.GetComponentInParent<InventoryPickup>() == null)
                    return false;
            return true;
        }

        private static void AddSpec(List<SupplyPlacement> placements, List<Vector3> reserved,
            string name, GameObject prefab, PrototypeInventory.ItemType item,
            int quantity, float seconds, Vector3 position)
        {
            placements.Add(new SupplyPlacement { name = name, prefab = prefab,
                item = item, quantity = quantity, seconds = seconds, position = position });
            reserved.Add(position);
        }

        [MenuItem("Alpha Project/Inventory/Configure Scrap Respawns")]
        public static void ConfigureScrapRespawns()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before updating scrap pickups.");

            SceneSetup[] openScenes = EditorSceneManager.GetSceneManagerSetup();
            EditorSceneManager.SaveOpenScenes();
            try
            {
                foreach (string path in ScenePaths)
                {
                    Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    Transform settlement = GameObject.Find("main settlement")?.transform;
                    int respawning = 0;
                    int permanent = 0;
                    foreach (InventoryPickup pickup in UnityEngine.Object.FindObjectsByType<InventoryPickup>(
                        FindObjectsInactive.Include, FindObjectsSortMode.None))
                    {
                        if (pickup.gameObject.scene != scene ||
                            pickup.Item != PrototypeInventory.ItemType.Scrap) continue;
                        float seconds = ScrapRespawnFor(pickup.transform.position, settlement);
                        pickup.ConfigureRespawn(seconds);
                        EditorUtility.SetDirty(pickup);
                        if (seconds > 0f) respawning++;
                        else permanent++;
                    }
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                    Debug.Log("Scrap respawn in " + path + ": " + respawning +
                        " respawning, " + permanent + " near settlement without respawn.");
                }
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(openScenes);
            }
        }

        private static float ScrapRespawnFor(Vector3 position, Transform settlement)
        {
            if (settlement != null &&
                (position - settlement.position).sqrMagnitude <=
                SettlementNoRespawnRadius * SettlementNoRespawnRadius)
                return 0f;
            return ScrapRespawnSeconds;
        }

        [MenuItem("Alpha Project/Inventory/Install Survival Supplies")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before installing supplies.");

            SceneSetup[] openScenes = EditorSceneManager.GetSceneManagerSetup();
            EditorSceneManager.SaveOpenScenes();
            try
            {
                foreach (string path in ScenePaths)
                {
                    Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    GameObject player = GameObject.Find("Player");
                    if (player == null) throw new InvalidOperationException("Player missing: " + path);
                    InstallInScene(scene, player.transform);
                    EditorSceneManager.SaveScene(scene);
                    Debug.Log("Installed survival supplies in " + path);
                }
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(openScenes);
            }
        }

        public static void InstallInScene(Scene scene, Transform player)
        {
            GameObject groupObject = GameObject.Find("Inventory Pickups");
            Transform group = groupObject != null ? groupObject.transform
                : new GameObject("Inventory Pickups").transform;

            GameObject medical = Load("Medical_Kit");
            GameObject bandage = Load("Bandage");
            GameObject scrap01 = Load("SM_Scrap_Metal_01");
            GameObject scrap02 = Load("SM_Scrap_Metal_02");
            GameObject scrap03 = Load("SM_Scrap_Metal_03");
            GameObject woods02 = Load("SM_Woods_02");
            GameObject woods03 = Load("SM_Woods_03");
            Material material = AssetDatabase.LoadAssetAtPath<Material>(SupplyMaterialPath);
            if (material == null) throw new InvalidOperationException("Survival URP material missing.");

            PrototypeInventory inventory = player.GetComponent<PrototypeInventory>();
            if (inventory == null) throw new InvalidOperationException("Inventory missing: " + scene.path);
            inventory.ConfigureSupplyPickupVisuals(medical, bandage, scrap01, woods03, material);
            EditorUtility.SetDirty(inventory);

            Place(group, player, "Medical Kit Pickup", medical, material,
                PrototypeInventory.ItemType.Medkit, 1, 0f, -2.6f, 4.2f);
            Place(group, player, "Bandage Pickup", bandage, material,
                PrototypeInventory.ItemType.Bandage, 1, 0f, -1.4f, 4.2f);
            Place(group, player, "Scrap Metal 01 Pickup", scrap01, material,
                PrototypeInventory.ItemType.Scrap, 5, 1.5f, 1.5f, 5.5f);
            Place(group, player, "Scrap Metal 02 Pickup", scrap02, material,
                PrototypeInventory.ItemType.Scrap, 8, 1.5f, 2.8f, 5.5f);
            Place(group, player, "Scrap Metal 03 Pickup", scrap03, material,
                PrototypeInventory.ItemType.Scrap, 10, 1.5f, 4.1f, 5.5f);
            Place(group, player, "Woods 02 Pickup", woods02, material,
                PrototypeInventory.ItemType.Wood, 10, 1.5f, -2.6f, 5.8f);
            Place(group, player, "Woods 03 Pickup", woods03, material,
                PrototypeInventory.ItemType.Wood, 5, 1.5f, -4f, 5.8f);
        }

        private static GameObject Load(string name)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabRoot + name + ".prefab");
            if (prefab == null) throw new InvalidOperationException("Missing survival prefab: " + name);
            return prefab;
        }

        private static void Place(Transform group, Transform player, string name,
            GameObject prefab, Material material, PrototypeInventory.ItemType item,
            int amount, float seconds,
            float x, float z)
        {
            Vector3 position = player.TransformPoint(new Vector3(x, 0f, z));
            position.y = GroundHeight(position, player.position.y - .1f) + .06f;
            PlaceWorld(group, new SupplyPlacement { name = name, prefab = prefab, item = item,
                quantity = amount, seconds = seconds, position = position }, material);
        }

        private static void PlaceWorld(Transform group, SupplyPlacement spec, Material material)
        {
            Transform existing = group.Find(spec.name);
            if (existing == null && spec.name == "Scrap Metal 01 Pickup")
                existing = group.Find("Scrap Pickup");
            GameObject pickup = existing != null ? existing.gameObject : new GameObject(spec.name);
            if (existing == null) pickup.transform.SetParent(group, false);
            foreach (Transform child in pickup.transform)
                if (child.name != "Item Visual") child.gameObject.SetActive(false);
            pickup.name = spec.name;
            pickup.transform.position = spec.position;

            Transform oldVisual = pickup.transform.Find("Item Visual");
            GameObject visual = oldVisual != null ? oldVisual.gameObject
                : (GameObject)PrefabUtility.InstantiatePrefab(spec.prefab, pickup.transform);
            visual.name = "Item Visual";
            visual.SetActive(true);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = material;
                renderer.sharedMaterials = materials;
            }
            InventoryPickup component = pickup.GetComponent<InventoryPickup>();
            if (component == null) component = pickup.AddComponent<InventoryPickup>();
            component.Configure(spec.item, spec.quantity, spec.seconds);
            Transform settlement = GameObject.Find("main settlement")?.transform;
            component.ConfigureRespawn(spec.item == PrototypeInventory.ItemType.Scrap
                ? ScrapRespawnFor(spec.position, settlement) : 0f);
            PickupPhysics.Ensure(pickup);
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
            if (Physics.Raycast(position + Vector3.up * 100f, Vector3.down,
                out RaycastHit hit, 200f, ~0, QueryTriggerInteraction.Ignore))
                return hit.point.y;
            return fallback;
        }
    }
}
