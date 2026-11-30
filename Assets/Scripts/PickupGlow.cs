using System.Collections.Generic;
using UnityEngine;

namespace AlphaProject
{
    // Makes Scrap and Wood pickups stand out by making their own surface glow
    // (a soft pulsing orange emission). No halo, no sparkles, no lights.
    // One manager pulses a handful of shared material clones from a single LateUpdate,
    // so the cost does not grow with the number of pickups.
    // Attached automatically by InventoryPickup.Start for Scrap/Wood.
    public sealed class PickupGlow : MonoBehaviour
    {
        // ---- Tunable look (values chosen by eye, adjust freely) ----
        private static readonly Color GlowColor = new Color(1f, .55f, .14f, 1f);
        private const float EmissionMin = .18f;   // surface glow pulse range
        private const float EmissionMax = .55f;
        private const float PulseSpeed = 2.4f;

        private static PickupGlow instance;
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private readonly HashSet<InventoryPickup> attached = new HashSet<InventoryPickup>();
        private readonly Dictionary<Material, Material> emissiveClones = new Dictionary<Material, Material>();

        public static bool ShouldGlow(PrototypeInventory.ItemType item) =>
            item == PrototypeInventory.ItemType.Scrap || item == PrototypeInventory.ItemType.Wood;

        public static void Attach(InventoryPickup pickup)
        {
            if (pickup == null || !ShouldGlow(pickup.Item)) return;
            if (instance == null)
            {
                var go = new GameObject("Pickup Glow FX");
                instance = go.AddComponent<PickupGlow>();
            }
            instance.Add(pickup);
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
            foreach (Material clone in emissiveClones.Values) if (clone != null) Destroy(clone);
        }

        private void Add(InventoryPickup pickup)
        {
            attached.RemoveWhere(p => p == null);
            if (!attached.Add(pickup)) return;
            foreach (Renderer r in pickup.VisualRoot.GetComponentsInChildren<Renderer>(true))
                if (!(r is ParticleSystemRenderer)) ApplyEmission(r);
        }

        private void ApplyEmission(Renderer renderer)
        {
            Material[] materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material source = materials[i];
                if (source == null || !source.HasProperty(EmissionColorId)) continue;
                if (!emissiveClones.TryGetValue(source, out Material clone))
                {
                    if (emissiveClones.ContainsValue(source)) continue; // already a glow clone
                    clone = new Material(source) { name = source.name + " (Pickup Glow)" };
                    clone.EnableKeyword("_EMISSION");
                    clone.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    emissiveClones.Add(source, clone);
                }
                materials[i] = clone;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = materials;
        }

        private void LateUpdate()
        {
            float pulse = .5f + .5f * Mathf.Sin(Time.time * PulseSpeed);
            Color emission = GlowColor * Mathf.Lerp(EmissionMin, EmissionMax, pulse);
            foreach (Material clone in emissiveClones.Values) clone.SetColor(EmissionColorId, emission);
        }
    }
}
