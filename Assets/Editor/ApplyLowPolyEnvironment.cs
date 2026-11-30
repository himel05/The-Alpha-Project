using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using AlphaProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject.Editor
{
    public static class ApplyLowPolyEnvironment
    {
        private const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
        private const string TerrainRoot = "Assets/Environment/PostApocalypticTerrain";
        private const string StyleRoot = TerrainRoot + "/LowPoly";
        private const string BuildingRoot = "Assets/Environment/BuildingParts/BasicBuilding/Prefabs";
        private const string NatureRoot = "Assets/Pandazole_Ultimate_Pack/Pandazole Nature Environment Pack";
        private const string PaintPrefabRoot = StyleRoot + "/PaintTrees";
        private const string DecorationName = "07 Low Poly Environment";

        private static readonly string[] LayerNames =
            { "WastelandSand", "CrackedEarth", "BrokenConcrete", "AshenMoss" };
        private static readonly Color32[] BaseColors =
        {
            new Color32(171, 151, 116, 255),
            new Color32(119, 105, 87, 255),
            new Color32(124, 125, 115, 255),
            new Color32(95, 107, 82, 255)
        };

        private static readonly string[] PaintBushNames =
            { "Bush_01", "Bush_05", "Bush_09" };

        private static string[] GetPaintPrefabNames()
        {
            string sourceDirectory = NatureRoot + "/Prefabs";
            if (!Directory.Exists(sourceDirectory))
                throw new DirectoryNotFoundException(sourceDirectory);

            var names = new List<string>(PaintBushNames);
            foreach (string path in Directory.GetFiles(sourceDirectory, "*.prefab"))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (Regex.IsMatch(name, @"^Tree_\d+_(Spring|Fall)$") ||
                    Regex.IsMatch(name, @"^TreeTrunk_\d+$"))
                    names.Add(name);
            }
            names.Sort(StringComparer.Ordinal);
            return names.ToArray();
        }

        [MenuItem("Alpha Project/Terrain/Register Paint Trees")]
        public static void RegisterPaintTrees()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before registering terrain trees.");
            if (SceneManager.GetActiveScene().path != ScenePath)
                throw new InvalidOperationException("Open ExplorationBlockout before registering terrain trees.");

            Directory.CreateDirectory(PaintPrefabRoot);
            AssetDatabase.Refresh();
            Material material = NatureMaterial();
            string[] names = GetPaintPrefabNames();
            var paintPrefabs = new List<GameObject>();
            foreach (string name in names)
                paintPrefabs.Add(CreatePaintPrefab(name, material));

            Terrain[] terrains = UnityEngine.Object.FindObjectsByType<Terrain>();
            if (terrains.Length == 0) throw new InvalidOperationException("No terrain tiles were found.");
            foreach (Terrain terrain in terrains)
            {
                if (terrain.terrainData.treeInstances.Length != 0)
                    throw new InvalidOperationException(
                        "Painted trees exist on " + terrain.name + ". Remove or preserve them before changing the tree catalog.");
            }
            int added = 0;
            int removed = 0;
            foreach (Terrain terrain in terrains)
            {
                TerrainData data = terrain.terrainData;
                var prototypes = new List<TreePrototype>(data.treePrototypes);
                removed += prototypes.RemoveAll(prototype =>
                    prototype.prefab != null &&
                    AssetDatabase.GetAssetPath(prototype.prefab).StartsWith(PaintPrefabRoot + "/", StringComparison.Ordinal) &&
                    Regex.IsMatch(prototype.prefab.name, @"^Tree_\d+_Winter_URP$"));
                foreach (GameObject prefab in paintPrefabs)
                {
                    if (prototypes.Exists(prototype => prototype.prefab == prefab)) continue;
                    prototypes.Add(new TreePrototype { prefab = prefab, bendFactor = 0f });
                    added++;
                }
                data.treePrototypes = prototypes.ToArray();
                EditorUtility.SetDirty(data);
            }
            AssetDatabase.SaveAssets();
            int trunkCount = Array.FindAll(names,
                name => name.StartsWith("TreeTrunk_", StringComparison.Ordinal)).Length;
            Debug.Log("Terrain Paint Trees: " + (paintPrefabs.Count - PaintBushNames.Length - trunkCount) +
                " Spring and Fall trees, " + trunkCount + " trunks, and " + PaintBushNames.Length +
                " bushes available on " + terrains.Length +
                " terrain tiles (" + added + " registrations added, " + removed +
                " older variants removed). No trees were painted.");
        }

        private static GameObject CreatePaintPrefab(string name, Material material)
        {
            string destination = PaintPrefabRoot + "/" + name + "_URP.prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(destination);
            if (existing != null)
            {
                if (existing.GetComponent<LODGroup>() != null) return existing;
                GameObject contents = PrefabUtility.LoadPrefabContents(destination);
                try
                {
                    ConfigurePaintPrefab(contents, material);
                    PrefabUtility.SaveAsPrefabAsset(contents, destination);
                }
                finally { PrefabUtility.UnloadPrefabContents(contents); }
                return AssetDatabase.LoadAssetAtPath<GameObject>(destination);
            }
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(
                NatureRoot + "/Prefabs/" + name + ".prefab");
            if (source == null) throw new InvalidOperationException("Missing environment prefab: " + name);

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            try
            {
                PrefabUtility.UnpackPrefabInstance(instance,
                    PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                instance.name = name + "_URP";
                ConfigurePaintPrefab(instance, material);
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(instance, destination);
                if (saved == null) throw new InvalidOperationException("Could not save paint prefab: " + destination);
                return saved;
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        private static void ConfigurePaintPrefab(GameObject root, Material material)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                throw new InvalidOperationException("Paint prefab has no renderer: " + root.name);
            foreach (Renderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = material;
                renderer.sharedMaterials = materials;
            }
            foreach (MeshCollider collider in root.GetComponentsInChildren<MeshCollider>(true))
                collider.convex = false;

            // Terrain treats a prefab with an LODGroup as a mesh tree, so URP Lit
            // materials render without the legacy Tree Editor shader requirement.
            LODGroup lodGroup = root.GetComponent<LODGroup>();
            if (lodGroup == null) lodGroup = root.AddComponent<LODGroup>();
            lodGroup.SetLODs(new[] { new LOD(.005f, renderers) });
            lodGroup.RecalculateBounds();
        }

        [MenuItem("Alpha Project/Terrain/Apply Low Poly Environment")]
        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before changing the map.");

            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                throw new InvalidOperationException("Open ExplorationBlockout before applying the environment.");

            GameObject map = GameObject.Find("Exploration Map");
            if (map == null) throw new InvalidOperationException("Exploration Map is missing.");

            Terrain[] terrains = UnityEngine.Object.FindObjectsByType<Terrain>();
            if (terrains.Length == 0) throw new InvalidOperationException("No terrain tiles were found.");

            Directory.CreateDirectory("Backups");
            Directory.CreateDirectory(StyleRoot);
            // Keep an exact scene copy before applying a visual pass to the existing layout.
            EditorSceneManager.SaveScene(scene);
            string backup = "Backups/ExplorationBlockout.before-low-poly-" +
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".unity";
            File.Copy(ScenePath, backup);

            try
            {
                for (int i = 0; i < LayerNames.Length; i++)
                {
                    EditorUtility.DisplayProgressBar("Low poly environment", "Creating terrain palette", i / 8f);
                    ApplyTerrainLayer(i);
                }

                foreach (Terrain terrain in terrains)
                {
                    // The terrain collider and height data remain in their original locations.
                    terrain.heightmapPixelError = 18f;
                    EditorUtility.SetDirty(terrain);
                }

                // Environment prefabs are intentionally left for manual Terrain painting.

                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log("Low poly terrain palette applied to " +
                    terrains.Length + " terrain tiles. Scene backup: " + backup);
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        private static void ApplyTerrainLayer(int index)
        {
            string name = LayerNames[index];
            string texturePath = StyleRoot + "/" + name + "LowPoly.png";
            if (!File.Exists(texturePath))
            {
                Texture2D texture = MakeFacetTexture(BaseColors[index], index * 71 + 13);
                File.WriteAllBytes(texturePath, texture.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(texture);
            }

            AssetDatabase.ImportAsset(texturePath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(texturePath) as TextureImporter;
            if (importer == null) throw new InvalidOperationException("Texture import failed: " + texturePath);
            importer.textureType = TextureImporterType.Default;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.sRGBTexture = true;
            importer.SaveAndReimport();

            TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(
                TerrainRoot + "/Layers/" + name + ".terrainlayer");
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (layer == null || imported == null)
                throw new InvalidOperationException("Terrain layer or palette texture is missing: " + name);
            layer.diffuseTexture = imported;
            layer.normalMapTexture = null;
            layer.tileSize = new Vector2(32f, 32f);
            layer.diffuseRemapMin = Vector4.zero;
            layer.diffuseRemapMax = Vector4.one;
            layer.metallic = 0f;
            layer.smoothness = 0f;
            EditorUtility.SetDirty(layer);
        }

        private static Texture2D MakeFacetTexture(Color32 baseColor, int seed)
        {
            const int size = 128;
            const int cells = 4;
            const int cellSize = size / cells;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int cx = x / cellSize, cy = y / cellSize;
                int triangle = (x % cellSize + y % cellSize < cellSize) ? 0 : 1;
                uint h = (uint)(seed + cx * 73856093 ^ cy * 19349663 ^ triangle * 83492791);
                h ^= h >> 13; h *= 1274126177u; h ^= h >> 16;
                float shade = 0.89f + (h % 7) * .035f;
                pixels[y * size + x] = new Color32(
                    (byte)Mathf.Clamp(Mathf.RoundToInt(baseColor.r * shade), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(baseColor.g * shade), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(baseColor.b * shade), 0, 255), 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        private static void DressMap(Transform map, Terrain[] terrains)
        {
            Transform root = new GameObject(DecorationName).transform;
            root.SetParent(map, false);
            root.gameObject.isStatic = true;

            Material stone = SolidMaterial("Low Poly Stone", new Color(.43f, .43f, .40f));
            Material iron = SolidMaterial("Low Poly Iron", new Color(.28f, .31f, .32f));
            Material nature = NatureMaterial();

            // Small prefab ruins sit outside the existing four building footprints.
            Vector2[] sites =
            {
                new Vector2(-74f, -44f), new Vector2(76f, -30f),
                new Vector2(-78f, 84f), new Vector2(72f, 100f)
            };
            for (int i = 0; i < sites.Length; i++)
                CreatePrefabRuin(root, map, terrains, sites[i], i, stone, iron);

            Transform district = map.Find("06 Small Ruined District");
            GameObject player = GameObject.Find("Player");
            Vector3[] hubs =
            {
                map.position,
                district != null ? district.position : map.position + Vector3.forward * 600f,
                player != null ? player.transform.position : map.position + Vector3.right * 600f
            };
            System.Random random = new System.Random(120826);
            for (int i = 0; i < 240; i++)
            {
                float angle = (float)(random.NextDouble() * Math.PI * 2);
                float radius = Mathf.Lerp(95f, 390f, (float)random.NextDouble());
                Vector3 candidate = hubs[i % hubs.Length]
                    + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                Vector3 mapPoint = map.InverseTransformPoint(candidate);
                Vector2 local = new Vector2(mapPoint.x, mapPoint.z);
                if (!TryGround(map, terrains, local, out Vector3 world, out float slope) || slope > 26f)
                    continue;
                string prefabName = i % 13 == 0 ? "Tree_01_Winter"
                    : i % 19 == 0 ? "Bones_01"
                    : i % 7 == 0 ? "Bush_" + (i % 8 + 1).ToString("D2")
                    : "HardRock_" + (i % 20 + 1).ToString("D2");
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    NatureRoot + "/Prefabs/" + prefabName + ".prefab");
                if (prefab == null) continue;
                GameObject prop = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root);
                prop.name = prefabName + " " + i.ToString("D3");
                prop.transform.position = world;
                prop.transform.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
                prop.transform.localScale *= Mathf.Lerp(.8f, 1.5f, (float)random.NextDouble());
                foreach (Renderer renderer in prop.GetComponentsInChildren<Renderer>(true))
                    renderer.sharedMaterial = nature;
                prop.isStatic = true;
            }
        }

        private static void CreatePrefabRuin(Transform root, Transform map, Terrain[] terrains,
            Vector2 site, int index, Material stone, Material iron)
        {
            if (!TryGround(map, terrains, site, out Vector3 world, out float slope) || slope > 12f)
                return;
            Transform group = new GameObject("Building Parts Outpost " + (index + 1)).transform;
            group.SetParent(root, false);
            group.position = world;
            group.rotation = map.rotation * Quaternion.Euler(0f, index * 47f, 0f);

            PlacePart(group, "Basic Base", new Vector3(-2.15f, 0f, 0f), 0f, stone);
            PlacePart(group, "Basic Base", Vector3.zero, 0f, stone);
            PlacePart(group, "Basic Base", new Vector3(2.15f, 0f, 0f), 0f, stone);
            PlacePart(group, "Wall With Window", new Vector3(-2.15f, 0f, 1.1f), 0f, stone);
            PlacePart(group, "Basic Wall", new Vector3(0f, 0f, 1.1f), 0f, stone);
            PlacePart(group, "Wall Armor", new Vector3(2.15f, 0f, 1.1f), 0f, iron);
            PlacePart(group, "Wall With Door", new Vector3(-3.2f, 0f, 0f), 90f, stone);
            PlacePart(group, "Garage Door Frame", new Vector3(3.2f, 0f, 0f), 90f, iron);
        }

        private static void PlacePart(Transform parent, string name, Vector3 localPosition,
            float yaw, Material material)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BuildingRoot + "/" + name + ".prefab");
            if (prefab == null) throw new InvalidOperationException("Building part is missing: " + name);
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            instance.name = name;
            instance.transform.localPosition = localPosition;
            instance.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = material;
                renderer.sharedMaterials = materials;
            }
            instance.isStatic = true;
        }

        private static bool TryGround(Transform map, Terrain[] terrains, Vector2 local,
            out Vector3 world, out float slope)
        {
            world = map.TransformPoint(new Vector3(local.x, 0f, local.y));
            foreach (Terrain terrain in terrains)
            {
                Vector3 p = world - terrain.transform.position;
                if (p.x < 0f || p.z < 0f || p.x > terrain.terrainData.size.x || p.z > terrain.terrainData.size.z)
                    continue;
                world.y = terrain.SampleHeight(world) + terrain.transform.position.y;
                slope = terrain.terrainData.GetSteepness(p.x / terrain.terrainData.size.x,
                    p.z / terrain.terrainData.size.z);
                return true;
            }
            slope = 0f;
            return false;
        }

        private static Material SolidMaterial(string name, Color color)
        {
            string path = StyleRoot + "/" + name.Replace(' ', '_') + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) throw new InvalidOperationException("URP Lit shader is missing.");
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0f);
            material.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material NatureMaterial()
        {
            string path = StyleRoot + "/Pandazole_URP.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Material source = AssetDatabase.LoadAssetAtPath<Material>(NatureRoot + "/Materials/PandaMat.mat");
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (source == null || shader == null)
                    throw new InvalidOperationException("Pandazole atlas or URP shader is missing.");
                material = new Material(shader) { name = "Pandazole URP" };
                material.SetTexture("_BaseMap", source.mainTexture);
                material.SetColor("_BaseColor", Color.white);
                material.SetFloat("_Smoothness", 0f);
                AssetDatabase.CreateAsset(material, path);
            }
            return material;
        }
    }
}
