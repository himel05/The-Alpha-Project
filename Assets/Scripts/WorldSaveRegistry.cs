using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AlphaProject
{
    [Serializable]
    public sealed class WorldSaveState
    {
        public BuildingRecord[] buildings;
        public PickupRecord[] pickups;
        // Scene pickup ids that existed when the save was made. Scene pickups added later
        // (not in this list) are kept on load instead of being treated as already collected.
        public string[] knownPickupIds;
        public string[] remainingWeapons;
        public HostileNpc.SaveState[] enemies;
        public AllyNpcSaveState allies;
    }

    [Serializable]
    public sealed class BuildingRecord
    {
        public string id, prefab, support, secondarySupport;
        public BuildingPartKind kind;
        public Vector3 position, scale;
        public Quaternion rotation;
        public Vector2 footprint;
        public int side;
        public bool opening, doorOpen;
    }

    [Serializable]
    public sealed class PickupRecord
    {
        public string id;
        public PrototypeInventory.ItemType item;
        public int quantity;
        public Vector3 position;
        public Quaternion rotation;
        public float respawnRemaining;
    }

    // IDs are captured before the world changes; sibling indexes are never recalculated after destruction.
    public sealed class WorldSaveRegistry
    {
        private readonly Dictionary<string, BuildingPlacedPart> originalBuildings = new();
        private readonly Dictionary<string, InventoryPickup> originalPickups = new();
        private readonly Dictionary<string, WeaponPickup> originalWeapons = new();
        private readonly Dictionary<BuildingPlacedPart, string> buildingIds = new();
        private readonly Dictionary<InventoryPickup, string> pickupIds = new();
        private readonly BasicBuildingMode buildingMode;
        private readonly PrototypeInventory inventory;

        public WorldSaveRegistry(BasicBuildingMode building, PrototypeInventory playerInventory)
        {
            buildingMode = building;
            inventory = playerInventory;
            if (buildingMode != null) buildingMode.PrepareSaveRegistry();
            foreach (var part in UnityEngine.Object.FindObjectsByType<BuildingPlacedPart>())
            {
                if (part.gameObject.layer == 2) continue;
                string id = SceneId(part.transform);
                originalBuildings[id] = part;
                buildingIds[part] = id;
            }
            foreach (var pickup in UnityEngine.Object.FindObjectsByType<InventoryPickup>())
            {
                string id = SceneId(pickup.transform);
                originalPickups[id] = pickup;
                pickupIds[pickup] = id;
            }
            foreach (var pickup in UnityEngine.Object.FindObjectsByType<WeaponPickup>())
                originalWeapons[SceneId(pickup.transform)] = pickup;
        }

        private static string SceneId(Transform transform)
        {
            string id = transform.name + "[" + transform.GetSiblingIndex() + "]";
            while (transform.parent != null)
            {
                transform = transform.parent;
                id = transform.name + "[" + transform.GetSiblingIndex() + "]/" + id;
            }
            return id;
        }

        private string BuildingId(BuildingPlacedPart part)
        {
            if (part == null) return null;
            if (!buildingIds.TryGetValue(part, out string id)) buildingIds[part] = id = "built:" + Guid.NewGuid();
            return id;
        }

        public WorldSaveState Capture()
        {
            var buildings = new List<BuildingRecord>();
            foreach (var part in UnityEngine.Object.FindObjectsByType<BuildingPlacedPart>())
            {
                if (part.gameObject.layer == 2 || !part.gameObject.activeInHierarchy) continue;
                var door = part.GetComponent<IBuildingDoor>();
                buildings.Add(new BuildingRecord { id = BuildingId(part), prefab = part.name,
                    kind = part.Kind, support = BuildingId(part.Support), secondarySupport = BuildingId(part.SecondarySupport),
                    position = part.transform.position, rotation = part.transform.rotation, scale = part.transform.localScale,
                    footprint = part.Footprint, side = part.WallSide, opening = part.HasDoorOpening,
                    doorOpen = door != null && door.DoorIsOpen });
            }
            var pickups = new List<PickupRecord>();
            foreach (var pickup in UnityEngine.Object.FindObjectsByType<InventoryPickup>())
            {
                pickupIds.TryGetValue(pickup, out string id);
                pickups.Add(new PickupRecord { id = id, item = pickup.Item, quantity = pickup.Quantity,
                    position = pickup.transform.position, rotation = pickup.transform.rotation,
                    respawnRemaining = pickup.RespawnRemaining });
            }
            return new WorldSaveState { buildings = buildings.ToArray(), pickups = pickups.ToArray(),
                knownPickupIds = originalPickups.Keys.ToArray(),
                remainingWeapons = originalWeapons.Where(p => p.Value != null && p.Value.gameObject.activeInHierarchy)
                    .Select(p => p.Key).ToArray(),
                enemies = UnityEngine.Object.FindObjectsByType<HostileNpc>()
                    .Select(npc => npc.CaptureState()).ToArray(),
                allies = AllyNpcBootstrap.Capture() };
        }

        // Called on a freshly reloaded scene, so absent objects can be removed without accumulating duplicates.
        public void Restore(WorldSaveState state)
        {
            var restored = new Dictionary<string, BuildingPlacedPart>();
            var records = state.buildings ?? Array.Empty<BuildingRecord>();
            var keptIds = new HashSet<string>(records.Select(r => r.id));
            foreach (var pair in originalBuildings)
                if (pair.Value != null && !keptIds.Contains(pair.Key)) Remove(pair.Value.gameObject);
            foreach (var record in records)
            {
                originalBuildings.TryGetValue(record.id, out var part);
                if (part == null)
                    part = buildingMode.RestoreBuilding(record.prefab, record.kind, record.position, record.rotation, record.scale);
                part.transform.SetPositionAndRotation(record.position, record.rotation);
                part.transform.localScale = record.scale;
                restored[record.id] = part;
                buildingIds[part] = record.id;
            }
            foreach (var record in records)
            {
                var part = restored[record.id];
                restored.TryGetValue(record.support ?? "", out var support);
                restored.TryGetValue(record.secondarySupport ?? "", out var second);
                part.Initialize(record.kind, support, record.side, record.footprint, record.opening, second);
                if (record.kind == BuildingPartKind.GarageDoor && part.GetComponent<GarageDoorController>() == null)
                    part.gameObject.AddComponent<GarageDoorController>();
                if (record.opening && part.transform.Find("Sliding Door/slide_door") != null
                    && part.GetComponent<SlidingDoorController>() == null) part.gameObject.AddComponent<SlidingDoorController>();
                var door = part.GetComponent<IBuildingDoor>();
                if (door != null && door.DoorIsOpen != record.doorOpen) door.ToggleDoor();
            }
            var pickupRecords = state.pickups ?? Array.Empty<PickupRecord>();
            var keptPickups = new HashSet<string>(pickupRecords.Where(r => r.id != null).Select(r => r.id));
            // Saves made before knownPickupIds existed cannot tell collected pickups from newly added ones,
            // so they keep every scene pickup.
            var knownPickups = state.knownPickupIds != null ? new HashSet<string>(state.knownPickupIds) : null;
            foreach (var pair in originalPickups)
                if (pair.Value != null && knownPickups != null && knownPickups.Contains(pair.Key)
                    && !keptPickups.Contains(pair.Key)) Remove(pair.Value.gameObject);
            foreach (var record in pickupRecords)
            {
                InventoryPickup pickup = null;
                if (record.id != null) originalPickups.TryGetValue(record.id, out pickup);
                if (pickup == null) pickup = inventory.CreateSavedDrop(record.item, Mathf.Max(1, record.quantity), record.position);
                pickup.transform.SetPositionAndRotation(record.position, record.rotation);
                pickup.RestoreQuantity(record.quantity, record.respawnRemaining);
            }
            var keptWeapons = new HashSet<string>(state.remainingWeapons ?? Array.Empty<string>());
            foreach (var pair in originalWeapons)
                if (pair.Value != null && !keptWeapons.Contains(pair.Key)) Remove(pair.Value.gameObject);
            var spawner = UnityEngine.Object.FindAnyObjectByType<ExplorationEnemySpawner>();
            if (spawner != null && state.enemies != null) spawner.RestoreEnemies(state.enemies);
            AllyNpcBootstrap.Restore(state.allies);
        }

        private static void Remove(GameObject obj) { obj.SetActive(false); UnityEngine.Object.Destroy(obj); }
    }
}
