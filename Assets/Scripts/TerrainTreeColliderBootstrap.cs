using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    // Gives every tree painted on a Terrain a solid trunk collider when a scene loads,
    // so the player, NPCs (CharacterController) and the Hound (Rigidbody + WheelColliders)
    // can no longer pass through them.
    //
    // Unity only makes terrain trees solid when the tree prefab itself has a Collider.
    // The trees used here (Environment/WastelandVillage/Trees) only have a MeshCollider,
    // which the terrain ignores for trees, so instead of
    // editing the asset packs this builds capsule colliders at runtime from the
    // terrain's tree instances. No scene or prefab edits are needed.
    public static class TerrainTreeColliderBootstrap
    {
        // Prototypes shorter than this (metres) are treated as bushes/grass and stay walk-through.
        public const float MinTreeHeight = 1.8f;
        // Trunk radius = prototype canopy width * this, clamped to the range below.
        public const float TrunkRadiusFraction = 0.1f;
        public const float MinTrunkRadius = 0.25f;
        public const float MaxTrunkRadius = 0.8f;
        // Prototypes whose prefab name contains one of these are never given colliders.
        private static readonly string[] SkipNameParts =
            { "grass", "shrub", "bush", "plant", "flower", "mushroom", "fern", "weed" };

        // Prints one line per tree type so you can see which ones became solid.
        public static bool LogPrototypes = true;

        private const int CollidersPerChunk = 256;
        private const string ContainerName = "Terrain Tree Colliders";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            int total = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Terrain terrain in root.GetComponentsInChildren<Terrain>(true))
                    total += Build(terrain, scene);
            if (total > 0)
                Debug.Log("[TerrainTreeColliders] Added " + total + " tree colliders in scene '" + scene.name + "'.");
        }

        private struct TrunkShape
        {
            public bool solid;
            public float radius;
            public float height;
            public float bottom; // offset of the mesh bottom from the tree pivot
        }

        private static int Build(Terrain terrain, Scene scene)
        {
            TerrainData data = terrain.terrainData;
            if (data == null || terrain.transform.Find(ContainerName) != null) return 0;
            TreePrototype[] prototypes = data.treePrototypes;
            TreeInstance[] instances = data.treeInstances;
            if (prototypes.Length == 0 || instances.Length == 0) return 0;

            var shapes = new TrunkShape[prototypes.Length];
            for (int i = 0; i < prototypes.Length; i++)
            {
                shapes[i] = Measure(prototypes[i].prefab);
                if (LogPrototypes && prototypes[i].prefab != null)
                    Debug.Log("[TerrainTreeColliders] " + terrain.name + " / " + prototypes[i].prefab.name + ": "
                        + (shapes[i].solid ? "solid, height " + shapes[i].height.ToString("0.0") + "m, radius "
                            + shapes[i].radius.ToString("0.00") + "m" : "walk-through"));
            }

            var container = new GameObject(ContainerName);
            container.layer = terrain.gameObject.layer;
            container.isStatic = true;
            container.transform.SetParent(terrain.transform, false);
            // Colliders are placed in world space below, so keep the container un-transformed.
            container.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            container.transform.localScale = Vector3.one;

            Vector3 origin = terrain.transform.position;
            Vector3 size = data.size;
            GameObject chunk = null;
            int inChunk = 0, count = 0;
            foreach (TreeInstance tree in instances)
            {
                if (tree.prototypeIndex < 0 || tree.prototypeIndex >= shapes.Length) continue;
                TrunkShape shape = shapes[tree.prototypeIndex];
                if (!shape.solid) continue;

                if (chunk == null || inChunk >= CollidersPerChunk)
                {
                    chunk = new GameObject("Chunk " + (count / CollidersPerChunk));
                    chunk.layer = container.layer;
                    chunk.isStatic = true;
                    chunk.transform.SetParent(container.transform, false);
                    inChunk = 0;
                }

                Vector3 pivot = origin + Vector3.Scale(tree.position, size);
                float height = Mathf.Max(shape.height * tree.heightScale, 0.5f);
                float radius = Mathf.Min(shape.radius * tree.widthScale, height * 0.5f);
                var capsule = chunk.AddComponent<CapsuleCollider>();
                capsule.direction = 1; // Y axis
                capsule.radius = radius;
                capsule.height = height;
                capsule.center = pivot + Vector3.up * (shape.bottom * tree.heightScale + height * 0.5f);
                inChunk++;
                count++;
            }

            if (count == 0) Object.Destroy(container);
            return count;
        }

        // Measures a tree prefab's mesh bounds (relative to its root pivot, including the
        // root's own scale) and decides whether it should be solid.
        private static TrunkShape Measure(GameObject prefab)
        {
            var shape = new TrunkShape();
            if (prefab == null) return shape;

            // Terrain Collider only turns Capsule/Box/Sphere colliders on the prefab root into
            // tree colliders. A MeshCollider (which the WastelandVillage trees use) is ignored by
            // the terrain, so those trees still need our capsule.
            Collider existing = prefab.GetComponent<Collider>();
            if (existing != null && !existing.isTrigger && !(existing is MeshCollider)) return shape;

            string lowerName = prefab.name.ToLowerInvariant();
            foreach (string part in SkipNameParts)
                if (lowerName.Contains(part)) return shape;

            Transform root = prefab.transform;
            // Pivot space: the root's rotation and scale are kept (that is how the prefab
            // looks), only its stored position is removed.
            Matrix4x4 toPivot = Matrix4x4.TRS(Vector3.zero, root.localRotation, root.localScale)
                * root.worldToLocalMatrix;
            bool any = false;
            Bounds bounds = default;
            var corners = new List<Vector3>(8);
            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null) continue;
                Matrix4x4 m = toPivot * filter.transform.localToWorldMatrix;
                Bounds b = mesh.bounds;
                corners.Clear();
                for (int x = -1; x <= 1; x += 2)
                    for (int y = -1; y <= 1; y += 2)
                        for (int z = -1; z <= 1; z += 2)
                            corners.Add(m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3(x, y, z))));
                foreach (Vector3 c in corners)
                {
                    if (!any) { bounds = new Bounds(c, Vector3.zero); any = true; }
                    else bounds.Encapsulate(c);
                }
            }
            if (!any || bounds.size.y < MinTreeHeight) return shape;

            float width = Mathf.Max(bounds.size.x, bounds.size.z);
            shape.solid = true;
            shape.height = bounds.size.y;
            shape.bottom = bounds.min.y;
            shape.radius = Mathf.Clamp(width * TrunkRadiusFraction, MinTrunkRadius, MaxTrunkRadius);
            return shape;
        }
    }
}
