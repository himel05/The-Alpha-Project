using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    [RequireComponent(typeof(FirstPersonController))]
    public sealed class PrototypeInventory : MonoBehaviour
    {
        public enum ItemType { Scrap, RifleAmmo, PistolAmmo, Ration, SniperAmmo, Medkit,
            Pistol, M4, Wood, Bandage }

        [Serializable]
        private sealed class Stack
        {
            public ItemType item;
            public int count;
        }

        [SerializeField, Min(1)] private int maxSlots = 20;
        [SerializeField, Min(1)] private int maxStack = 99;
        [SerializeField] private List<Stack> stacks = new List<Stack>();
        [SerializeField, Range(0, 100)] private int health = 100;
        [SerializeField] private GameObject pistolAmmoPickupVisual;
        [SerializeField] private GameObject rifleAmmoPickupVisual;
        [SerializeField] private GameObject sniperAmmoPickupVisual;
        [SerializeField] private GameObject medicalKitPickupVisual;
        [SerializeField] private GameObject bandagePickupVisual;
        [SerializeField] private GameObject scrapPickupVisual;
        [SerializeField] private GameObject woodPickupVisual;
        [SerializeField] private Material supplyPickupMaterial;

        public void ConfigureAmmoPickupVisuals(GameObject pistol, GameObject rifle, GameObject sniper)
        {
            pistolAmmoPickupVisual = pistol;
            rifleAmmoPickupVisual = rifle;
            sniperAmmoPickupVisual = sniper;
        }

        public void ConfigureSupplyPickupVisuals(GameObject medicalKit, GameObject bandage,
            GameObject scrap, GameObject wood, Material material)
        {
            medicalKitPickupVisual = medicalKit;
            bandagePickupVisual = bandage;
            scrapPickupVisual = scrap;
            woodPickupVisual = wood;
            supplyPickupMaterial = material;
        }

        private FirstPersonController controller;
        private bool open;
        private bool previousBuildingMode;
        private CursorLockMode previousCursorLock;
        private bool previousCursorVisible;
        private float previousTimeScale;
        private int selectedIndex = -1;
        private InventoryPickup nearby;
        private InventoryPickup lootingPickup;
        private float lootCompleteAt;
        private HostileLoot nearbyCorpse;
        private HostileLoot lootTarget;
        private string status = "";
        private float statusUntil;
        private float invulnerableUntil;
        private readonly ModelPreviewCache modelPreviews = new ModelPreviewCache();
        private GameObject rationPreview;

        public int Health => health;
        public bool IsOpen => open;
        public void CloseMenu() { if (open) SetOpen(false); }

        [Serializable]
        public sealed class SaveState
        {
            public int health;
            public int[] counts;
        }

        public SaveState CaptureState()
        {
            var result = new SaveState { health = health, counts = new int[Enum.GetValues(typeof(ItemType)).Length] };
            for (int i = 0; i < result.counts.Length; i++) result.counts[i] = Count((ItemType)i);
            return result;
        }

        public void RestoreState(SaveState state)
        {
            if (state == null) return;
            CloseMenu();
            stacks.Clear();
            health = Mathf.Clamp(state.health, 1, 100);
            if (state.counts != null)
                for (int i = 0; i < Mathf.Min(state.counts.Length, Enum.GetValues(typeof(ItemType)).Length); i++)
                    Add((ItemType)i, Mathf.Max(0, state.counts[i]));
            selectedIndex = -1;
        }

        public void ApplyDamage(int amount)
        {
            if (amount <= 0 || Time.time < invulnerableUntil) return;
            health = Mathf.Max(0, health - amount);
            if (health > 0) return;

            GameObject marker = GameObject.Find("main settlement");
            Vector3 destination = marker != null ? marker.transform.position : transform.position;
            if (Physics.Raycast(destination + Vector3.up * 100f, Vector3.down,
                out RaycastHit ground, 250f, ~(1 << 2), QueryTriggerInteraction.Ignore))
                destination = ground.point + Vector3.up * 0.2f;
            if (controller != null) controller.RespawnAt(destination);
            health = 100;
            invulnerableUntil = Time.time + 3f;
            ShowStatus("Respawned at Main Settlement");
        }

        public int Count(ItemType item)
        {
            int total = 0;
            foreach (Stack stack in stacks)
                if (stack.item == item) total += stack.count;
            return total;
        }

        public int Add(ItemType item, int quantity)
        {
            if (quantity <= 0) return 0;
            int remaining = quantity;
            foreach (Stack stack in stacks)
            {
                if (stack.item != item || stack.count >= maxStack) continue;
                int amount = Mathf.Min(maxStack - stack.count, remaining);
                stack.count += amount;
                remaining -= amount;
                if (remaining == 0) break;
            }
            while (remaining > 0 && stacks.Count < maxSlots)
            {
                int amount = Mathf.Min(maxStack, remaining);
                stacks.Add(new Stack { item = item, count = amount });
                remaining -= amount;
            }
            return quantity - remaining;
        }

        public int Take(ItemType item, int quantity)
        {
            int remaining = Mathf.Max(0, quantity);
            for (int i = stacks.Count - 1; i >= 0 && remaining > 0; i--)
            {
                Stack stack = stacks[i];
                if (stack.item != item) continue;
                int amount = Mathf.Min(stack.count, remaining);
                stack.count -= amount;
                remaining -= amount;
                if (stack.count == 0) stacks.RemoveAt(i);
            }
            selectedIndex = Mathf.Clamp(selectedIndex, -1, stacks.Count - 1);
            return quantity - remaining;
        }

        private void Awake()
        {
            controller = GetComponent<FirstPersonController>();
            if (stacks.Count == 0)
            {
                // Open world: pistol ammo comes from the quest giver together with the pistol.
                if (!AllyNpcBootstrap.PlayerStartsUnarmed(gameObject.scene.name))
                    Add(ItemType.PistolAmmo, 45);
                Add(ItemType.Ration, 2);
            }
        }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (open) modelPreviews.RenderPending();
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (open && lootTarget != null && keyboard.eKey.wasPressedThisFrame)
            {
                SetOpen(false);
                return;
            }
            if (keyboard.iKey.wasPressedThisFrame)
            {
                BasicBuildingMode building = GetComponent<BasicBuildingMode>();
                if (open || building == null || !building.IsActive) SetOpen(!open);
            }
            if (open)
            {
                lootingPickup = null;
                return;
            }

            nearby = null;
            nearbyCorpse = null;
            float corpseDistance = 9f;
            foreach (HostileLoot corpse in HostileLoot.Active)
            {
                if (corpse == null || corpse.IsEmpty) continue;
                float distance = (corpse.transform.position - transform.position).sqrMagnitude;
                if (distance < corpseDistance)
                {
                    corpseDistance = distance;
                    nearbyCorpse = corpse;
                }
            }
            float bestDistance = 9f;
            foreach (InventoryPickup pickup in InventoryPickup.Active)
            {
                if (pickup == null || pickup.Quantity <= 0) continue;
                float distance = (pickup.transform.position - transform.position).sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    nearby = pickup;
                }
            }
            if (lootingPickup != null)
            {
                if (lootingPickup != nearby || lootingPickup.Quantity <= 0)
                    lootingPickup = null;
                else if (Time.time >= lootCompleteAt)
                {
                    CollectPickup(lootingPickup);
                    lootingPickup = null;
                    nearby = null;
                    return;
                }
                else return;
            }
            if (nearby != null && keyboard.eKey.wasPressedThisFrame)
            {
                if (nearby.LootDuration > 0f)
                {
                    lootingPickup = nearby;
                    lootCompleteAt = Time.time + nearby.LootDuration;
                }
                else CollectPickup(nearby);
                return;
            }
            if (nearbyCorpse != null && keyboard.eKey.wasPressedThisFrame)
            {
                lootTarget = nearbyCorpse;
                SetOpen(true);
            }
        }

        private void CollectPickup(InventoryPickup pickup)
        {
            if (pickup == null || pickup.Quantity <= 0) return;
            int accepted = Add(pickup.Item, pickup.Quantity);
            if (accepted > 0)
            {
                ShowStatus(DisplayName(pickup.Item) + " +" + accepted);
                pickup.Collect(accepted);
            }
            else ShowStatus("Inventory full");
        }

        private void SetOpen(bool value)
        {
            if (open == value) return;
            open = value;
            if (open)
            {
                previousBuildingMode = controller.BuildingMode;
                previousCursorLock = Cursor.lockState;
                previousCursorVisible = Cursor.visible;
                previousTimeScale = Time.timeScale;
                controller.BuildingMode = true;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Time.timeScale = 0f;
            }
            else
            {
                controller.BuildingMode = previousBuildingMode;
                Time.timeScale = previousTimeScale;
                Cursor.lockState = previousCursorLock;
                Cursor.visible = previousCursorVisible;
                lootTarget = null;
            }
        }

        private void OnDisable()
        {
            if (open) SetOpen(false);
            modelPreviews.Dispose();
        }

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay || HoundGarageStation.AnyOpen || BasicBuildingMode.AnyActive) return;
            if (!open)
            {
                float hudOffset = CyberHud.TopLeftReserved;
                if (!CyberHud.IsActive) // the cyber HUD draws the HP bar instead
                    GUI.Box(new Rect(24f, 106f, 120f, 28f), "Health " + health + "/100");
                if (lootingPickup != null && lootingPickup == nearby)
                    GUI.Box(new Rect(Screen.width * .5f - 145f, Screen.height - 118f, 290f, 32f),
                        "Looting " + DisplayName(nearby.Item) + "  " +
                        Mathf.CeilToInt(Mathf.Max(0f, lootCompleteAt - Time.time) * 10f) / 10f + "s");
                else if (nearby != null)
                    GUI.Box(new Rect(Screen.width * .5f - 145f, Screen.height - 118f, 290f, 32f),
                        "E: " + (nearby.LootDuration > 0f ? "Loot " : "Pick up ") +
                        DisplayName(nearby.Item) + " x" + nearby.Quantity);
                else if (nearbyCorpse != null)
                    GUI.Box(new Rect(Screen.width * .5f - 145f, Screen.height - 118f, 290f, 32f),
                        "E: Search hostile inventory");
                if (Time.unscaledTime < statusUntil)
                    GUI.Box(new Rect(Screen.width * .5f - 120f, Screen.height - 158f, 240f, 32f), status);
                if (GUI.Button(new Rect(24f, 138f + hudOffset, 120f, 26f), "I: Inventory"))
                    SetOpen(true);
                return;
            }

            Matrix4x4 previousMatrix = GUI.matrix;
            float scale = Mathf.Min(1f, (Screen.height - 24f) / 640f,
                (Screen.width - 24f) / (lootTarget != null ? 700f : 430f));
            scale = Mathf.Max(0.1f, scale);
            GUI.matrix = previousMatrix * Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            try { DrawInventory(scale); }
            finally { GUI.matrix = previousMatrix; }
        }

        private void DrawInventory(float scale)
        {
            float width = 430f, height = 640f;
            float combinedWidth = lootTarget != null ? 700f : width;
            Rect panel = new Rect((Screen.width / scale - combinedWidth) * .5f,
                (Screen.height / scale - height) * .5f,
                width, height);
            GUI.Box(panel, lootTarget != null ? "Inventory  (E/I to close)" : "Inventory  (I to close)");
            if (GUI.Button(new Rect(panel.x + width - 86f, panel.y + 2f, 76f, 24f),
                "Close"))
            {
                SetOpen(false);
                return;
            }
            GUI.Label(new Rect(panel.x + 18f, panel.y + 30f, width - 36f, 24f),
                "Health " + health + "/100    Slots " + stacks.Count + "/" + maxSlots);
            for (int i = 0; i < maxSlots && i < 20; i++)
            {
                int column = i % 4, row = i / 4;
                Rect slot = new Rect(panel.x + 18f + column * 99f,
                    panel.y + 66f + row * 72f, 94f, 66f);
                Color background = GUI.backgroundColor;
                if (i == selectedIndex) GUI.backgroundColor = new Color(.45f, .85f, .55f);
                bool chosen = GUI.Button(slot, i < stacks.Count
                    ? new GUIContent("", DisplayName(stacks[i].item)) : new GUIContent("Empty"));
                GUI.backgroundColor = background;
                if (i < stacks.Count)
                {
                    Texture thumbnail = GetItemPreview(stacks[i].item);
                    if (thumbnail != null) GUI.DrawTexture(new Rect(slot.x + 4f, slot.y + 3f,
                        slot.width - 8f, slot.height - 6f), thumbnail, ScaleMode.ScaleToFit);
                    GUI.Label(new Rect(slot.x + 60f, slot.y + 44f, 32f, 20f), "x" + stacks[i].count);
                }
                if (chosen) selectedIndex = i < stacks.Count ? i : -1;
            }
            if (selectedIndex >= 0 && selectedIndex < stacks.Count)
            {
                Stack selected = stacks[selectedIndex];
                Texture selectedModel = GetItemPreview(selected.item);
                if (selectedModel != null) GUI.DrawTexture(new Rect(panel.x + 18f, panel.y + 432f,
                    160f, 160f), selectedModel, ScaleMode.ScaleToFit);
                GUI.Label(new Rect(panel.x + 190f, panel.y + 454f, 220f, 25f),
                    DisplayName(selected.item) + " x" + selected.count);
                if ((selected.item == ItemType.Bandage || selected.item == ItemType.Medkit) && GUI.Button(
                    new Rect(panel.x + 190f, panel.y + 500f, 80f, 28f), "Use"))
                {
                    if (health < 100)
                    {
                        health = Mathf.Min(100, health +
                            (selected.item == ItemType.Medkit ? 50 : 20));
                        Take(selected.item, 1);
                    }
                    else ShowStatus("Health is full");
                }
                if (GUI.Button(new Rect(panel.x + 282f, panel.y + 500f, 80f, 28f), "Drop"))
                    Drop(selected.item);
            }
            if (Time.unscaledTime < statusUntil)
                GUI.Label(new Rect(panel.x + 18f, panel.y + 608f, 390f, 24f), status);
            else if (!string.IsNullOrEmpty(GUI.tooltip))
                GUI.Label(new Rect(panel.x + 18f, panel.y + 608f, 390f, 24f), GUI.tooltip);
            if (lootTarget != null) DrawCorpseInventory(panel);
        }

        private void DrawCorpseInventory(Rect playerPanel)
        {
            Rect panel = new Rect(playerPanel.x + 440f, playerPanel.y, 260f, playerPanel.height);
            GUI.Box(panel, "Hostile inventory");
            float y = panel.y + 40f;
            if (lootTarget.HasWeapon)
            {
                string label = "Take " + lootTarget.WeaponName +
                    " (" + lootTarget.LoadedRounds + " loaded)";
                if (GUI.Button(new Rect(panel.x + 12f, y, 236f, 42f), label))
                {
                    if (lootTarget.TakeWeapon(GetComponent<PrototypeWeapon>()))
                        ShowStatus("Took " + lootTarget.WeaponName);
                    else ShowStatus("Inventory full");
                }
                y += 50f;
            }
            DrawLootItem(panel, ref y, lootTarget.AmmoType, lootTarget.ReserveRounds);
            DrawLootItem(panel, ref y, ItemType.Ration, lootTarget.Food);
            DrawLootItem(panel, ref y, ItemType.Medkit, lootTarget.Medkits);
            if (lootTarget.IsEmpty)
                GUI.Label(new Rect(panel.x + 12f, y + 8f, 236f, 28f), "Empty");
        }

        private void DrawLootItem(Rect panel, ref float y, ItemType item, int count)
        {
            if (count <= 0) return;
            if (GUI.Button(new Rect(panel.x + 12f, y, 236f, 42f),
                "Take " + DisplayName(item) + " x" + count))
            {
                int taken = lootTarget.TakeItem(this, item);
                ShowStatus(taken > 0 ? DisplayName(item) + " +" + taken : "Inventory full");
            }
            y += 50f;
        }

        private void Drop(ItemType item)
        {
            if (Take(item, 1) != 1) return;
            CreateSavedDrop(item, 1, transform.position + transform.forward * 1.6f + Vector3.up * .3f);
            ShowStatus("Dropped " + DisplayName(item));
        }

        public InventoryPickup CreateSavedDrop(ItemType item, int quantity, Vector3 position)
        {
            GameObject drop = new GameObject();
            drop.name = DisplayName(item) + " Pickup";
            drop.transform.position = position;
            GameObject prefab = GetItemVisual(item);
            if (prefab != null)
            {
                GameObject visual = Instantiate(prefab, drop.transform);
                visual.name = "Item Visual";
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                if (supplyPickupMaterial != null && (item == ItemType.Medkit ||
                    item == ItemType.Bandage || item == ItemType.Scrap || item == ItemType.Wood))
                    foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
                    {
                        Material[] materials = renderer.sharedMaterials;
                        for (int i = 0; i < materials.Length; i++) materials[i] = supplyPickupMaterial;
                        renderer.sharedMaterials = materials;
                    }
            }
            else
            {
                GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
                visual.name = "Crate Visual";
                visual.transform.SetParent(drop.transform, false);
                visual.transform.localScale = Vector3.one * .35f;
                visual.transform.localPosition = Vector3.up * .175f;
            }
            InventoryPickup pickup = drop.AddComponent<InventoryPickup>();
            pickup.Configure(item, quantity);
            return pickup;
        }

        private GameObject GetItemVisual(ItemType item)
        {
            return item == ItemType.PistolAmmo ? pistolAmmoPickupVisual
                : item == ItemType.RifleAmmo ? rifleAmmoPickupVisual
                : item == ItemType.SniperAmmo ? sniperAmmoPickupVisual
                : item == ItemType.Medkit ? medicalKitPickupVisual
                : item == ItemType.Bandage ? bandagePickupVisual
                : item == ItemType.Scrap ? scrapPickupVisual
                : item == ItemType.Wood ? woodPickupVisual : null;
        }

        private Texture GetItemPreview(ItemType item)
        {
            GameObject source = GetItemVisual(item);
            if (item == ItemType.Ration)
            {
                if (rationPreview == null)
                    rationPreview = Resources.Load<GameObject>("RationInventoryPreview");
                source = rationPreview;
            }
            if (item == ItemType.Pistol || item == ItemType.M4)
            {
                PrototypeWeapon playerWeapon = GetComponent<PrototypeWeapon>();
                if (playerWeapon != null) source = playerWeapon.GetInventoryPreviewModel(item);
            }
            Material material = item == ItemType.Medkit || item == ItemType.Bandage ||
                item == ItemType.Scrap || item == ItemType.Wood ? supplyPickupMaterial : null;
            return modelPreviews.Get((int)item, source, material);
        }

        private void ShowStatus(string message)
        {
            status = message;
            statusUntil = Time.unscaledTime + 2.5f;
        }

        public static string DisplayName(ItemType item)
        {
            switch (item)
            {
                case ItemType.RifleAmmo: return "Rifle Ammo";
                case ItemType.PistolAmmo: return "Pistol Ammo";
                case ItemType.SniperAmmo: return "Sniper Ammo";
                case ItemType.Ration: return "Ration";
                case ItemType.Medkit: return "Medical Kit";
                case ItemType.Bandage: return "Bandage";
                case ItemType.Wood: return "Wood";
                case ItemType.Pistol: return "Pistol";
                case ItemType.M4: return "M4 Rifle";
                default: return "Scrap";
            }
        }
    }
}
