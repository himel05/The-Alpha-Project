using System.Collections.Generic;
using UnityEngine;

namespace AlphaProject
{
    public sealed class WeaponPickup : MonoBehaviour
    {
        private static readonly List<WeaponPickup> active = new List<WeaponPickup>();

        [SerializeField] private string weaponName;
        [SerializeField] private PrototypeInventory.ItemType ammunition;
        [SerializeField, Min(0)] private int reserveRounds;

        public static IReadOnlyList<WeaponPickup> Active => active;
        public string WeaponName => weaponName;
        public PrototypeInventory.ItemType Ammunition => ammunition;
        public int ReserveRounds => reserveRounds;

        public void Configure(string name, PrototypeInventory.ItemType ammo, int rounds)
        {
            weaponName = name;
            ammunition = ammo;
            reserveRounds = Mathf.Max(0, rounds);
        }

        public void Collect()
        {
            GameplayFeedback.Sound("Pickup", transform.position);
            Destroy(gameObject);
        }

        private void Awake() { PickupPhysics.Ensure(gameObject); }

        private void OnEnable() { if (!active.Contains(this)) active.Add(this); }
        private void OnDisable() { active.Remove(this); }
    }
}
