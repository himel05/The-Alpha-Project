using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject.Editor
{
    /// <summary>Editor-only surface painting. Never changes terrain heights or scene geometry.</summary>
    public static class PostApocalypticTerrainPainter
    {
        public const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
        public const string Root = "Assets/Environment/PostApocalypticTerrain";
        private const string Output = "Tools/TerrainStyle";
        private static readonly string[] Names = { "WastelandSand", "CrackedEarth", "AshenMoss", "BrokenConcrete" };
        // All periods divide the existing 1000 m tile size, keeping shared layers in phase.
        private static readonly float[] TileSizes = { 8f, 10f, 8f, 10f };
        private static readonly Color[] Tints = {
            new Color(1f, .95f, .85f), new Color(.92f, .90f, .83f),
            new Color(.76f, .94f, .73f), new Color(.86f, .90f, .84f)
        };

        private static Terrain[] Terrains()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) throw new InvalidOperationException("Open ExplorationBlockout first.");
            Terrain[] terrains = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Terrain>())
                .Where(t => t.terrainData != null && t.isActiveAndEnabled).OrderBy(t => t.transform.position.x)
                .ThenBy(t => t.transform.position.z).ToArray();
            if (terrains.Length == 0) throw new InvalidOperationException("No active terrain in ExplorationBlockout.");
            if (terrains.Select(t => t.terrainData).Distinct().Count() != terrains.Length)
                throw new InvalidOperationException("Terrain tiles must have independent TerrainData assets.");
            foreach (Terrain terrain in terrains)
                if (terrain.transform.lossyScale != Vector3.one || terrain.transform.rotation != Quaternion.identity)
                    throw new InvalidOperationException("Terrain transforms must have unit scale and no rotation.");
            return terrains;
        }

        private static Bounds MapBounds(Terrain[] terrains)
        {
            Bounds bounds = new Bounds(terrains[0].transform.position, Vector3.zero);
            foreach (Terrain terrain in terrains)
            {
                bounds.Encapsulate(terrain.transform.position);
                bounds.Encapsulate(terrain.transform.position + terrain.terrainData.size);
            }
            return bounds;
        }

        [MenuItem("Alpha Project/Terrain/Apply Wasteland and Muted City")]
        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Terrain[] terrains = Terrains();
            Bounds bounds = MapBounds(terrains);
            Directory.CreateDirectory(Output);
            // Validate every source before making changes.
            foreach (string name in Names)
                if (!File.Exists(Root + "/Textures/" + name + ".png"))
                    throw new FileNotFoundException("Missing generated terrain texture: " + name);
            string backup = Backup(terrains);
            var report = new StringBuilder();
            report.AppendLine("Post-apocalyptic terrain surface report");
            report.AppendLine("Scene: " + ScenePath);
            report.AppendLine("Backup: " + backup);
            report.AppendLine("Bounds: " + bounds + "; city centre XZ: " + bounds.center.x + ", " + bounds.center.z);
            var before = terrains.ToDictionary(t => t, t => HeightHash(t.terrainData));
            TerrainLayer[] layers = CreateLayers();
            Material terrainMaterial = GetTerrainMaterial();
            try
            {
                for (int i = 0; i < terrains.Length; ++i)
                {
                    Terrain terrain = terrains[i];
                    TerrainData data = terrain.terrainData;
                    EditorUtility.DisplayProgressBar("Wasteland / muted city", terrain.name, (float)i / terrains.Length);
                    Undo.RegisterCompleteObjectUndo(data, "Paint post-apocalyptic surface");
                    Undo.RecordObject(terrain, "Set terrain surface material");
                    data.terrainLayers = layers;
                    data.alphamapResolution = Mathf.Max(data.alphamapResolution, 512);
                    data.baseMapResolution = Mathf.Max(data.baseMapResolution, 1024);
                    int width = data.alphamapWidth, height = data.alphamapHeight;
                    var weights = new float[height, width, 4];
                    var totals = new double[4];
                    Vector3 origin = terrain.transform.position;
                    for (int z = 0; z < height; ++z)
                    for (int x = 0; x < width; ++x)
                    {
                        float u = (float)x / (width - 1), v = (float)z / (height - 1);
                        float wx = origin.x + u * data.size.x, wz = origin.z + v * data.size.z;
                        float slope = data.GetSteepness(u, v);
                        // Average the two sides at shared boundaries so brush masks stay continuous.
                        if (x == 0 || z == 0 || x == width - 1 || z == height - 1)
                            slope = SharedSlope(terrains, wx, wz);
                        Vector4 w = Weights(wx, wz, slope, bounds);
                        for (int channel = 0; channel < 4; ++channel)
                        {
                            weights[z, x, channel] = w[channel];
                            totals[channel] += w[channel];
                        }
                    }
                    data.SetAlphamaps(0, 0, weights);
                    terrain.materialTemplate = terrainMaterial;
                    terrain.basemapDistance = 1400f;
                    terrain.Flush();
                    EditorUtility.SetDirty(data);
                    EditorUtility.SetDirty(terrain);
                    string after = HeightHash(data);
                    if (before[terrain] != after) throw new InvalidOperationException("Height data changed: " + terrain.name);
                    report.AppendLine(terrain.name + " | size=" + data.size + " | alpha=" + width + "x" + height +
                        " | heights unchanged=" + after + " | mean sand/earth/moss/concrete=" +
                        string.Join("/", totals.Select(value => (value / (width * height)).ToString("F3"))));
                }
                AssetDatabase.SaveAssets();
                Scene scene = SceneManager.GetActiveScene();
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Validate(terrains, report);
                File.WriteAllText(Output + "/validation.txt", report.ToString());
                FrameMap();
                Debug.Log("Terrain style applied to " + terrains.Length + " tiles. Heights preserved. " + Output + "/validation.txt");
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        private static Vector4 Weights(float x, float z, float slope, Bounds bounds)
        {
            float span = Mathf.Min(bounds.size.x, bounds.size.z);
            float nx = (x - bounds.center.x) / (span * .5f);
            float nz = (z - bounds.center.z) / (span * .5f);
            float broad = Mathf.PerlinNoise(x * .0028f + 41.1f, z * .0028f + 72.6f);
            float patches = Mathf.PerlinNoise(x * .014f + 111f, z * .014f + 22f);
            float fine = Mathf.PerlinNoise(x * .051f + 19f, z * .051f + 67f);
            // Irregular broad transition, without a circular painted outline.
            float radius = Mathf.Sqrt(nx * nx + nz * nz) + (broad - .5f) * .16f;
            float city = 1f - Smooth(.29f, .72f, radius);
            float steep = Smooth(18f, 43f, slope);
            float moss = city * (.40f + .43f * Smooth(.23f, .76f, patches)) * (1f - .86f * steep);
            float concrete = city * (.20f + .27f * (1f - patches));
            float sand = (1f - city) * (.62f + .25f * broad) * (1f - .78f * steep);
            float earth = .15f + (1f - city) * (.12f + .20f * patches) + .75f * steep;

            // Faded road traces in the city basin. Broken edges retain pockets of vegetation.
            float streetX = Mathf.Abs(Mathf.Repeat(x - bounds.center.x + 86f, 172f) - 86f);
            float streetZ = Mathf.Abs(Mathf.Repeat(z - bounds.center.z + 74f, 148f) - 74f);
            float street = 1f - Smooth(5.5f, 11f + fine * 4f, Mathf.Min(streetX, streetZ));
            float core = 1f - Smooth(.18f, .45f, radius);
            street *= core * (1f - steep) * Smooth(.24f, .70f, patches);
            moss *= 1f - .80f * street;
            concrete += .85f * street;
            Vector4 weights = new Vector4(sand + .01f, earth, moss + .005f, concrete + .005f);
            return weights / (weights.x + weights.y + weights.z + weights.w);
        }

        private static float Smooth(float low, float high, float value)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(low, high, value));
        }

        private static float SharedSlope(Terrain[] terrains, float x, float z)
        {
            float total = 0f;
            int count = 0;
            foreach (Terrain terrain in terrains)
            {
                Vector3 origin = terrain.transform.position, size = terrain.terrainData.size;
                if (x < origin.x - .01f || x > origin.x + size.x + .01f ||
                    z < origin.z - .01f || z > origin.z + size.z + .01f) continue;
                total += terrain.terrainData.GetSteepness(Mathf.Clamp01((x - origin.x) / size.x), Mathf.Clamp01((z - origin.z) / size.z));
                count++;
            }
            return count == 0 ? 0f : total / count;
        }

        private static TerrainLayer[] CreateLayers()
        {
            Directory.CreateDirectory(Root + "/Layers");
            Directory.CreateDirectory(Root + "/Normals");
            AssetDatabase.Refresh();
            var layers = new TerrainLayer[Names.Length];
            for (int i = 0; i < Names.Length; ++i)
            {
                string diffusePath = Root + "/Textures/" + Names[i] + ".png";
                var importer = (TextureImporter)AssetImporter.GetAtPath(diffusePath);
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.alphaSource = TextureImporterAlphaSource.None;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.mipmapEnabled = true;
                importer.maxTextureSize = 2048;
                importer.npotScale = TextureImporterNPOTScale.ToNearest;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();

                // Let Unity derive gentle micro-normal detail from an unchanged source copy.
                string normalPath = Root + "/Normals/" + Names[i] + "_Normal.png";
                if (!File.Exists(normalPath)) File.Copy(diffusePath, normalPath);
                AssetDatabase.ImportAsset(normalPath, ImportAssetOptions.ForceSynchronousImport);
                var normalImporter = (TextureImporter)AssetImporter.GetAtPath(normalPath);
                normalImporter.textureType = TextureImporterType.NormalMap;
                normalImporter.convertToNormalmap = true;
                normalImporter.heightmapScale = .025f;
                normalImporter.sRGBTexture = false;
                normalImporter.wrapMode = TextureWrapMode.Repeat;
                normalImporter.filterMode = FilterMode.Trilinear;
                normalImporter.anisoLevel = 8;
                normalImporter.mipmapEnabled = true;
                normalImporter.npotScale = TextureImporterNPOTScale.ToNearest;
                normalImporter.maxTextureSize = 2048;
                normalImporter.textureCompression = TextureImporterCompression.CompressedHQ;
                normalImporter.SaveAndReimport();

                string layerPath = Root + "/Layers/" + Names[i] + ".terrainlayer";
                TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(layerPath);
                if (layer == null) { layer = new TerrainLayer(); AssetDatabase.CreateAsset(layer, layerPath); }
                layer.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(diffusePath);
                layer.normalMapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
                layer.tileSize = Vector2.one * TileSizes[i];
                layer.tileOffset = Vector2.zero;
                layer.metallic = 0f;
                layer.smoothness = .045f;
                layer.smoothnessSource = TerrainLayerSmoothnessSource.ConstantOnly;
                layer.normalScale = .45f;
                layer.diffuseRemapMin = Vector4.zero;
                Color tint = Tints[i];
                layer.diffuseRemapMax = new Vector4(tint.r, tint.g, tint.b, 1f);
                EditorUtility.SetDirty(layer);
                layers[i] = layer;
            }
            return layers;
        }

        private static Material GetTerrainMaterial()
        {
            string path = Root + "/WastelandTerrain.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
                if (shader == null) throw new InvalidOperationException("URP Terrain/Lit shader is missing.");
                material = new Material(shader) { name = "Wasteland Terrain" };
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetFloat("_EnableHeightBlend", 0f);
            material.DisableKeyword("_TERRAIN_BLEND_HEIGHT");
            EditorUtility.SetDirty(material);
            return material;
        }

        private static string Backup(Terrain[] terrains)
        {
            string folder = "Backups/TerrainStyle-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(folder);
            File.Copy(ScenePath, folder + "/ExplorationBlockout.unity");
            foreach (Terrain terrain in terrains)
            {
                string path = AssetDatabase.GetAssetPath(terrain.terrainData);
                File.Copy(path, folder + "/" + Path.GetFileName(path));
                if (File.Exists(path + ".meta")) File.Copy(path + ".meta", folder + "/" + Path.GetFileName(path) + ".meta");
            }
            return folder;
        }

        private static string HeightHash(TerrainData data)
        {
            float[,] heights = data.GetHeights(0, 0, data.heightmapResolution, data.heightmapResolution);
            byte[] bytes = new byte[heights.Length * sizeof(float)];
            Buffer.BlockCopy(heights, 0, bytes, 0, bytes.Length);
            using (SHA256 hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
        }

        private static void Validate(Terrain[] terrains, StringBuilder report)
        {
            float maxSumError = 0f, maxSeamError = 0f;
            var maps = terrains.ToDictionary(t => t, t => t.terrainData.GetAlphamaps(0, 0,
                t.terrainData.alphamapWidth, t.terrainData.alphamapHeight));
            foreach (Terrain terrain in terrains)
            {
                float[,,] map = maps[terrain];
                if (terrain.terrainData.terrainLayers.Length != 4) throw new InvalidOperationException("Expected four terrain layers.");
                for (int z = 0; z < map.GetLength(0); ++z)
                for (int x = 0; x < map.GetLength(1); ++x)
                {
                    float sum = 0f;
                    for (int i = 0; i < 4; ++i)
                    {
                        float weight = map[z, x, i];
                        if (float.IsNaN(weight) || weight < 0f || weight > 1f) throw new InvalidOperationException("Invalid terrain weight.");
                        sum += weight;
                    }
                    maxSumError = Mathf.Max(maxSumError, Mathf.Abs(sum - 1f));
                }
                foreach (Terrain other in terrains)
                {
                    Vector3 p = terrain.transform.position, q = other.transform.position, size = terrain.terrainData.size;
                    float[,,] next = maps[other];
                    bool east = Mathf.Abs(p.x + size.x - q.x) < .01f && Mathf.Abs(p.z - q.z) < .01f;
                    bool north = Mathf.Abs(p.z + size.z - q.z) < .01f && Mathf.Abs(p.x - q.x) < .01f;
                    if (!east && !north) continue;
                    int samples = east ? map.GetLength(0) : map.GetLength(1);
                    for (int s = 0; s < samples; ++s)
                    for (int c = 0; c < 4; ++c)
                    {
                        int ns = Mathf.RoundToInt((float)s / (samples - 1) * ((east ? next.GetLength(0) : next.GetLength(1)) - 1));
                        float a = east ? map[s, map.GetLength(1) - 1, c] : map[map.GetLength(0) - 1, s, c];
                        float b = east ? next[ns, 0, c] : next[0, ns, c];
                        maxSeamError = Mathf.Max(maxSeamError, Mathf.Abs(a - b));
                    }
                }
            }
            report.AppendLine("Maximum stored weight sum error: " + maxSumError);
            report.AppendLine("Maximum shared edge channel error: " + maxSeamError);
            if (maxSumError > .012f || maxSeamError > .015f) throw new InvalidOperationException("Terrain blending validation failed.");
            report.AppendLine("PASS: 4 layers, finite normalized weights, continuous shared masks, unchanged heights.");
        }

        [MenuItem("Alpha Project/Terrain/Frame Styled Map")]
        public static void FrameMap()
        {
            Terrain[] terrains = Terrains();
            Bounds bounds = MapBounds(terrains);
            Selection.activeGameObject = null;
            SceneView view = SceneView.lastActiveSceneView;
            if (view != null)
            {
                Vector3 pivot = new Vector3(bounds.center.x, 50f, bounds.center.z);
                view.LookAtDirect(pivot, Quaternion.Euler(58f, 0f, 0f), bounds.size.x * .65f);
                view.Repaint();
            }
        }

        [MenuItem("Alpha Project/Terrain/Export Surface Previews")]
        public static void CapturePreviews()
        {
            Terrain[] terrains = Terrains();
            Bounds bounds = MapBounds(terrains);
            Directory.CreateDirectory(Output);
            Vector3 centre = new Vector3(bounds.center.x, 0f, bounds.center.z);
            RenderPreview("overview", centre + new Vector3(0f, 2400f, -2200f), centre + Vector3.up * 40f, 1800, 1200, 52f);
            RenderPreview("city", centre + new Vector3(180f, 95f, -200f), centre + new Vector3(0f, 0f, 40f), 1600, 1000, 58f);
            Vector3 surface = centre + new Vector3(75f, 0f, -90f);
            Terrain tile = terrains.First(t => surface.x >= t.transform.position.x &&
                surface.x <= t.transform.position.x + t.terrainData.size.x &&
                surface.z >= t.transform.position.z && surface.z <= t.transform.position.z + t.terrainData.size.z);
            surface.y = tile.SampleHeight(surface) + tile.transform.position.y;
            RenderPreview("surface", surface + new Vector3(5f, 7f, -8f), surface, 1400, 1000, 55f);
        }

        private static void RenderPreview(string name, Vector3 position, Vector3 target, int width, int height, float fov)
        {
            GameObject go = new GameObject("Temporary Terrain Preview") { hideFlags = HideFlags.HideAndDontSave };
            Camera camera = go.AddComponent<Camera>();
            RenderTexture rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            Texture2D image = null;
            try
            {
                camera.transform.position = position;
                camera.transform.LookAt(target);
                camera.fieldOfView = fov;
                camera.nearClipPlane = .5f;
                camera.farClipPlane = 10000f;
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.targetTexture = rt;
                camera.Render();
                RenderTexture.active = rt;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                File.WriteAllBytes(Output + "/" + name + ".png", image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                if (image != null) UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
