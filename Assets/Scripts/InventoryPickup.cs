using System.Collections.Generic;
using UnityEngine;

namespace AlphaProject
{
    public sealed class InventoryPickup : MonoBehaviour
    {
        private static readonly List<InventoryPickup> active = new List<InventoryPickup>();
        [SerializeField] private PrototypeInventory.ItemType item;
        [SerializeField, Min(1)] private int quantity = 1;
        [SerializeField, Min(0f)] private float lootDuration;
        [SerializeField, Min(0f)] private float respawnSeconds;

        private int originalQuantity;
        private Vector3 originalPosition;
        private Quaternion originalRotation;
        private GameObject visual;
        private Collider pickupCollider;
        private Rigidbody body;
        private float respawnAt;

        public static IReadOnlyList<InventoryPickup> Active => active;
        public PrototypeInventory.ItemType Item => item;
        public int Quantity => quantity;
        public float LootDuration => lootDuration;
        public float RespawnSeconds => respawnSeconds;
        public Transform VisualRoot => visual != null ? visual.transform : transform;
        public bool IsPresent => quantity > 0 && (visual == null || visual.activeInHierarchy);
        public float RespawnRemaining => respawnAt > 0f ? Mathf.Max(.01f, respawnAt - Time.time) : 0f;

        public void RestoreQuantity(int amount, float remaining)
        {
            quantity = Mathf.Max(0, amount);
            respawnAt = quantity == 0 && respawnSeconds > 0f ? Time.time + Mathf.Max(.01f, remaining) : 0f;
            if (visual != null) visual.SetActive(quantity > 0);
            if (pickupCollider != null) pickupCollider.enabled = quantity > 0;
            if (body != null) { body.detectCollisions = quantity > 0; body.isKinematic = quantity == 0; }
        }

        public void Configure(PrototypeInventory.ItemType type, int amount, float seconds = 0f)
        {
            item = type;
            quantity = Mathf.Max(1, amount);
            lootDuration = Mathf.Max(0f, seconds);
        }

        public void ConfigureRespawn(float seconds)
        {
            respawnSeconds = Mathf.Max(0f, seconds);
            originalQuantity = quantity;
        }

        public void Collect(int amount)
        {
            if (amount > 0 && quantity > 0) GameplayFeedback.Sound("Pickup", transform.position);
            quantity = Mathf.Max(0, quantity - amount);
            if (quantity != 0) return;
            // Scrap and Wood (crafting materials) can respawn; everything else is used up.
            bool material = item == PrototypeInventory.ItemType.Scrap || item == PrototypeInventory.ItemType.Wood;
            if (!material || respawnSeconds <= 0f)
            {
                Destroy(gameObject);
                return;
            }

            respawnAt = Time.time + respawnSeconds;
            if (visual != null) visual.SetActive(false);
            if (pickupCollider != null) pickupCollider.enabled = false;
            if (body != null)
            {
                body.detectCollisions = false;
                body.isKinematic = true;
            }
        }

        private void Awake()
        {
            originalQuantity = quantity;
            originalPosition = transform.position;
            originalRotation = transform.rotation;
            PickupPhysics.Ensure(gameObject);
            visual = transform.Find("Item Visual")?.gameObject;
            pickupCollider = GetComponent<Collider>();
            body = GetComponent<Rigidbody>();
        }

        // Start runs after CreateSavedDrop has called Configure, so the item type is known here.
        private void Start() => PickupGlow.Attach(this);

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (respawnAt <= 0f || Time.time < respawnAt) return;
            respawnAt = 0f;
            quantity = originalQuantity;
            transform.SetPositionAndRotation(originalPosition, originalRotation);
            if (visual != null) visual.SetActive(true);
            if (pickupCollider != null) pickupCollider.enabled = true;
            if (body != null)
            {
                body.detectCollisions = true;
                body.isKinematic = false;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        private void OnEnable() { if (!active.Contains(this)) active.Add(this); }
        private void OnDisable() { active.Remove(this); }
    }
}
