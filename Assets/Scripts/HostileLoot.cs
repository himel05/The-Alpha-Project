using System.Collections.Generic;
using UnityEngine;

namespace AlphaProject
{
    // The dead NPC remains the container. Nothing is spawned on the ground.
    public sealed class HostileLoot : MonoBehaviour
    {
        private static readonly List<HostileLoot> active = new List<HostileLoot>();
        private HostileNpc.WeaponKind weaponKind;
        private GameObject equippedWeaponVisual;
        private bool hasWeapon;
        private int loadedRounds;
        private int reserveRounds;
        private int food;
        private int medkits;

        public static IReadOnlyList<HostileLoot> Active => active;
        public bool HasWeapon => hasWeapon;
        public string WeaponName => weaponKind == HostileNpc.WeaponKind.Rifle ? "M4" : "Pistol";
        public PrototypeInventory.ItemType AmmoType => weaponKind == HostileNpc.WeaponKind.Rifle
            ? PrototypeInventory.ItemType.RifleAmmo : PrototypeInventory.ItemType.PistolAmmo;
        public int LoadedRounds => loadedRounds;
        public int ReserveRounds => reserveRounds;
        public int Food => food;
        public int Medkits => medkits;
        public bool IsEmpty => !hasWeapon && reserveRounds <= 0 && food <= 0 && medkits <= 0;
        public void RestoreWeaponPresence(bool present)
        {
            hasWeapon = present;
            if (equippedWeaponVisual != null) equippedWeaponVisual.SetActive(present);
        }

        public void Configure(HostileNpc.WeaponKind kind, Transform characterVisual,
            int magazineRounds, int spareRounds, int foodCount, int medkitCount)
        {
            weaponKind = kind;
            equippedWeaponVisual = characterVisual != null
                ? characterVisual.Find("Equipped Weapon")?.gameObject : null;
            if (characterVisual != null && equippedWeaponVisual == null)
                foreach (Transform child in characterVisual.GetComponentsInChildren<Transform>(true))
                    if (child.name == "Equipped Weapon") { equippedWeaponVisual = child.gameObject; break; }
            hasWeapon = true;
            loadedRounds = Mathf.Max(0, magazineRounds);
            reserveRounds = Mathf.Max(0, spareRounds);
            food = Mathf.Max(0, foodCount);
            medkits = Mathf.Max(0, medkitCount);
        }

        public bool TakeWeapon(PrototypeWeapon weapon)
        {
            if (!hasWeapon || weapon == null) return false;
            bool duplicate = weapon.OwnsWeapon(WeaponName);
            if (!weapon.TryReceiveLootedWeapon(WeaponName, loadedRounds)) return false;
            if (duplicate) reserveRounds += loadedRounds;
            hasWeapon = false;
            loadedRounds = 0;
            if (equippedWeaponVisual != null) equippedWeaponVisual.SetActive(false);
            GameplayFeedback.Sound("Pickup", transform.position);
            return true;
        }

        public int TakeItem(PrototypeInventory inventory, PrototypeInventory.ItemType type)
        {
            if (inventory == null) return 0;
            int available = type == AmmoType ? reserveRounds
                : type == PrototypeInventory.ItemType.Ration ? food
                : type == PrototypeInventory.ItemType.Medkit ? medkits : 0;
            int accepted = inventory.Add(type, available);
            if (accepted > 0) GameplayFeedback.Sound("Pickup", transform.position);
            if (type == AmmoType) reserveRounds -= accepted;
            else if (type == PrototypeInventory.ItemType.Ration) food -= accepted;
            else if (type == PrototypeInventory.ItemType.Medkit) medkits -= accepted;
            return accepted;
        }

        private void OnEnable() { if (!active.Contains(this)) active.Add(this); }
        private void OnDisable() { active.Remove(this); }
    }
}
