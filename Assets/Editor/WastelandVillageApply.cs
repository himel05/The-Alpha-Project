using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace AlphaProject.Editor
{
    public static partial class RoadsideBuildings
    {
        [MenuItem("Alpha Project/Environment/Apply Wasteland Village Style")]
        public static void ApplyWastelandStyle()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open ExplorationBlockout in edit mode.");
            if (GameObject.Find(StyleGroup) != null) throw new InvalidOperationException("The village style is already applied.");
            var network = UnityEngine.Object.FindFirstObjectByType<SplineRoadNetwork>();
            var container = network.GetComponent<SplineContainer>();
            string splineSnapshot = EditorJsonUtility.ToJson(container);
            var terrains = Terrain.activeTerrains;
            var hashes = terrains.ToDictionary(t => t, t => StyleHeightHash(t.terrainData));
            var treeCounts = terrains.ToDictionary(t => t, t => t.terrainData.treeInstanceCount);
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save scene before styling.");
            string backup = "Backups/WastelandVillage-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(backup);
            File.Copy(ScenePath, backup + "/ExplorationBlockout.unity");
            foreach (Terrain t in terrains)
            {
                string path = AssetDatabase.GetAssetPath(t.terrainData);
                File.Copy(path, backup + "/" + Path.GetFileName(path));
            }
            foreach (string folder in new[] { "Materials", "Layers", "Trees", "Meshes" }) Directory.CreateDirectory(StylePath + "/" + folder);
            AssetDatabase.Refresh();
            var report = new StringBuilder("Wasteland village visual pass\nBackup: " + backup + "\n");
            var details = new GameObject(StyleGroup);
            try
            {
                EditorUtility.DisplayProgressBar("Wasteland village", "Grounding buildings and clearing area markers", .1f);
                Renderer[] markers = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true))
                    .Where(r => r.name == "area" || r.name == "area (1)" || r.name == "gunner settlement area").ToArray();
                foreach (Renderer marker in markers)
                {
                    marker.enabled = false;
                    foreach (Collider collider in marker.GetComponents<Collider>()) collider.enabled = false;
                }
                report.AppendLine("Reference area renderers/colliders disabled: " + markers.Length);
                List<Transform> buildings = new List<Transform>();
                foreach (string rootName in new[] { RootName, RuinsRoot })
                {
                    GameObject root = GameObject.Find(rootName);
                    if (root == null) continue;
                    foreach (Transform district in root.transform)
                        foreach (Transform building in district) buildings.Add(building);
                }
                var footings = new RuinsMeshBuilder();
                Material concrete = AssetDatabase.LoadAssetAtPath<Material>("Assets/Environment/SmallRuinedDistrict/Materials/Broken Grey Concrete.mat");
                foreach (Transform building in buildings)
                {
                    Bounds bounds = CombinedBounds(building.gameObject);
                    Vector3[] corners = { new Vector3(bounds.min.x, 0, bounds.min.z), new Vector3(bounds.max.x, 0, bounds.min.z),
                        new Vector3(bounds.max.x, 0, bounds.max.z), new Vector3(bounds.min.x, 0, bounds.max.z) };
                    float[] h = corners.Select(p => Ground(new Vector2(p.x, p.z))).ToArray();
                    float top = Mathf.Max(h.Max(), Ground(new Vector2(bounds.center.x, bounds.center.z))) + .035f;
                    building.position += Vector3.up * (top - bounds.min.y);
                    if (PrefabUtility.IsPartOfPrefabInstance(building)) PrefabUtility.RecordPrefabInstancePropertyModifications(building);
                    if (h.Max() - h.Min() > .22f)
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            int j = (i + 1) % 4;
                            footings.Quad(corners[i] + Vector3.up * (h[i] - .15f), corners[i] + Vector3.up * top,
                                corners[j] + Vector3.up * top, corners[j] + Vector3.up * (h[j] - .15f));
                        }
                    }
                    if (building.name.StartsWith("Permanent House"))
                        foreach (Renderer renderer in building.GetComponentsInChildren<Renderer>())
                        {
                            renderer.sharedMaterials = renderer.sharedMaterials.Select(m => StyleMaterial(m, "WeatheredWood", new Color(.68f, .74f, .77f))).ToArray();
                            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                        }
                }
                if (footings.VertexCount > 0) SaveStyleMesh(details.transform, "Terrain fitted foundations", footings.Finish("Terrain fitted foundations"), new[] { concrete }, true);
                report.AppendLine("Buildings grounded on real terrain: " + buildings.Count);

                EditorUtility.DisplayProgressBar("Wasteland village", "Applying terrain and dormant vegetation assets", .3f);
                var layerCopies = new Dictionary<TerrainLayer, TerrainLayer>();
                var treeCopies = new Dictionary<GameObject, GameObject>();
                foreach (Terrain terrain in terrains)
                {
                    TerrainData data = terrain.terrainData;
                    data.terrainLayers = data.terrainLayers.Select(layer =>
                    {
                        if (layerCopies.TryGetValue(layer, out TerrainLayer copy)) return copy;
                        copy = UnityEngine.Object.Instantiate(layer);
                        copy.name = layer.name + " Weathered";
                        string texturePath = "Assets/Environment/PostApocalypticTerrain/Textures/" + layer.name + ".png";
                        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
                        if (texture != null) copy.diffuseTexture = texture;
                        copy.tileSize = Vector2.one * (layer.name == "BrokenConcrete" ? 10f : 8f);
                        copy.normalMapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Environment/PostApocalypticTerrain/Normals/" + layer.name + "_Normal.png");
                        copy.normalScale = .32f; copy.smoothness = 0;
                        copy.diffuseRemapMax = new Vector4(.86f, .80f, .66f, 1f);
                        AssetDatabase.CreateAsset(copy, StylePath + "/Layers/" + copy.name + ".terrainlayer");
                        layerCopies.Add(layer, copy);
                        return copy;
                    }).ToArray();
                    TreePrototype[] prototypes = data.treePrototypes;
                    for (int i = 0; i < prototypes.Length; i++)
                    {
                        if (prototypes[i].prefab == null) continue;
                        GameObject source = prototypes[i].prefab;
                        if (!treeCopies.TryGetValue(source, out GameObject variant))
                        {
                            string sourcePath = AssetDatabase.GetAssetPath(source);
                            string alternate = sourcePath.Replace("_Spring_", "_Fall_");
                            if (source.name.StartsWith("Tree_") && int.TryParse(source.name.Split('_')[1], out int number) && number % 3 == 0)
                                alternate = "Assets/Environment/PostApocalypticTerrain/LowPoly/PaintTrees/TreeTrunk_" + number.ToString("D2") + "_URP.prefab";
                            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(alternate) ?? source;
                            GameObject temp = UnityEngine.Object.Instantiate(model);
                            foreach (Renderer r in temp.GetComponentsInChildren<Renderer>(true))
                                r.sharedMaterials = r.sharedMaterials.Select(m => StyleMaterial(m, "DormantFoliage", new Color(.65f, .59f, .43f))).ToArray();
                            variant = PrefabUtility.SaveAsPrefabAsset(temp, StylePath + "/Trees/" + source.name + "_Weathered.prefab");
                            UnityEngine.Object.DestroyImmediate(temp);
                            treeCopies.Add(source, variant);
                        }
                        prototypes[i].prefab = variant;
                    }
                    data.treePrototypes = prototypes;
                    EditorUtility.SetDirty(data);
                    terrain.Flush();
                }
                report.AppendLine("Terrain layers: " + layerCopies.Count + "; dormant vegetation variants: " + treeCopies.Count);

                EditorUtility.DisplayProgressBar("Wasteland village", "Fitting imported road and sidewalk assets", .6f);
                var settings = new SerializedObject(network);
                settings.FindProperty("useImportedLaneAtlas").boolValue = true;
                settings.FindProperty("textureRepeatMeters").floatValue = 16f;
                settings.FindProperty("splineTextureRepeatMeters").arraySize = 0;
                settings.FindProperty("damageSpacing").floatValue = 21f;
                settings.ApplyModifiedPropertiesWithoutUndo();
                Material roadMaterial = StyleMaterial(AssetDatabase.LoadAssetAtPath<Material>("Assets/ModularLowpolyStreetsFree/Materials/Roads/Road-1-line.mat"), "FadedAsphalt", new Color(.80f, .78f, .70f));
                network.GetComponent<MeshRenderer>().sharedMaterial = roadMaterial;
                network.Rebuild();
                int sidewalkModules = AddAssetSidewalks(details.transform, network, container);
                report.AppendLine("Imported asphalt/centre/edge markings applied to " + container.Splines.Count + " splines; sidewalk modules=" + sidewalkModules);

                EditorUtility.DisplayProgressBar("Wasteland village", "Adding abandoned street details", .8f);
                AddStreetDetails(details.transform, network, container, buildings, report);
                ApplyDustyLighting(details);
                foreach (Terrain terrain in terrains)
                    if (StyleHeightHash(terrain.terrainData) != hashes[terrain] || terrain.terrainData.treeInstanceCount != treeCounts[terrain])
                        throw new InvalidOperationException("Terrain heights or tree count changed.");
                if (EditorJsonUtility.ToJson(container) != splineSnapshot) throw new InvalidOperationException("Spline routes changed.");
                Mesh roadMesh = network.GetComponent<MeshFilter>().sharedMesh;
                if (roadMesh == null || network.GetComponent<MeshCollider>().sharedMesh != roadMesh) throw new InvalidOperationException("Road collision missing.");
                if (details.GetComponentsInChildren<Renderer>().Any(r => r.sharedMaterials.Any(m => m == null || !m.shader.isSupported)))
                    throw new InvalidOperationException("Unsupported detail material.");
                report.AppendLine("PASS: terrain heights, tree counts and spline routes preserved; road collider rebuilt; supported materials.");
                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                File.WriteAllText("Tools/RoadsideBuildings/style-validation.txt", report.ToString());
                ViewWastelandVillage();
                Debug.Log("Wasteland village style applied. Tools/RoadsideBuildings/style-validation.txt");
            }
            catch (Exception e)
            {
                File.WriteAllText("Tools/RoadsideBuildings/style-failed.txt", report + "\n" + e);
                throw;
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        private static Material StyleMaterial(Material source, string label, Color tint)
        {
            if (source == null) throw new InvalidOperationException("Missing material: " + label);
            string id = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
            string path = StylePath + "/Materials/" + label + "-" + id + ".mat";
            Material result = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (result != null) return result;
            result = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = label + " " + source.name };
            Texture texture = source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap") : source.mainTexture;
            result.SetTexture("_BaseMap", texture);
            result.SetColor("_BaseColor", tint);
            result.SetFloat("_Smoothness", .08f);
            result.SetFloat("_Metallic", label == "RustedVehicle" ? .15f : 0f);
            if (source.HasProperty("_BumpMap") && source.GetTexture("_BumpMap") != null)
            {
                result.SetTexture("_BumpMap", source.GetTexture("_BumpMap"));
                result.SetFloat("_BumpScale", .5f);
                result.EnableKeyword("_NORMALMAP");
            }
            AssetDatabase.CreateAsset(result, path);
            return result;
        }

        private static void SaveStyleMesh(Transform parent, string name, Mesh mesh, Material[] materials, bool collision)
        {
            string path = StylePath + "/Meshes/" + name + ".asset";
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved != null)
            {
                // Update native mesh buffers as well as serialized data so existing
                // renderers immediately show the rebuilt geometry in the Scene view.
                saved.Clear();
                saved.indexFormat = mesh.indexFormat;
                saved.vertices = mesh.vertices;
                saved.normals = mesh.normals;
                saved.tangents = mesh.tangents;
                saved.uv = mesh.uv;
                saved.colors = mesh.colors;
                saved.subMeshCount = mesh.subMeshCount;
                for (int i = 0; i < mesh.subMeshCount; i++) saved.SetIndices(mesh.GetIndices(i), mesh.GetTopology(i), i);
                saved.bounds = mesh.bounds;
                saved.UploadMeshData(false);
                UnityEngine.Object.DestroyImmediate(mesh);
                mesh = saved;
                EditorUtility.SetDirty(mesh);
            }
            else AssetDatabase.CreateAsset(mesh, path);
            Transform existing = parent.Find(name);
            var go = existing != null ? existing.gameObject : new GameObject(name);
            go.transform.SetParent(parent, false);
            (go.GetComponent<MeshFilter>() ?? go.AddComponent<MeshFilter>()).sharedMesh = mesh;
            (go.GetComponent<MeshRenderer>() ?? go.AddComponent<MeshRenderer>()).sharedMaterials = materials;
            if (collision)
            {
                var collider = go.GetComponent<MeshCollider>() ?? go.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.sharedMesh = mesh;
            }
        }

        private static string StyleHeightHash(TerrainData data)
        {
            float[,] heights = data.GetHeights(0, 0, data.heightmapResolution, data.heightmapResolution);
            byte[] bytes = new byte[heights.Length * 4]; Buffer.BlockCopy(heights, 0, bytes, 0, bytes.Length);
            using (SHA256 hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(bytes));
        }

        private static void ApplyDustyLighting(GameObject root)
        {
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(.56f, .55f, .49f);
            RenderSettings.fogStartDistance = 180f; RenderSettings.fogEndDistance = 1450f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.43f, .48f, .50f);
            RenderSettings.ambientEquatorColor = new Color(.36f, .34f, .29f);
            RenderSettings.ambientGroundColor = new Color(.19f, .18f, .15f);
            Light sun = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).FirstOrDefault(l => l.type == LightType.Directional);
            if (sun != null) { sun.color = new Color(1f, .89f, .73f); sun.intensity = 1.2f; sun.transform.rotation = Quaternion.Euler(34, 325, 0); sun.shadows = LightShadows.Soft; }
            if (RenderSettings.skybox != null)
            {
                var sky = new Material(RenderSettings.skybox) { name = "Dusty afternoon sky" };
                if (sky.HasProperty("_SkyTint")) sky.SetColor("_SkyTint", new Color(.52f, .54f, .56f));
                if (sky.HasProperty("_AtmosphereThickness")) sky.SetFloat("_AtmosphereThickness", 1.35f);
                if (sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", .85f);
                AssetDatabase.CreateAsset(sky, StylePath + "/Materials/Dusty afternoon sky.mat");
                RenderSettings.skybox = sky;
            }
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, StylePath + "/Wasteland atmosphere.asset");
            var color = profile.Add<ColorAdjustments>(true);
            color.saturation.Override(-28f); color.contrast.Override(8f); color.postExposure.Override(.05f);
            var tone = profile.Add<Tonemapping>(true); tone.mode.Override(TonemappingMode.ACES);
            var volume = root.AddComponent<Volume>(); volume.isGlobal = true; volume.priority = 5; volume.sharedProfile = profile;
            AssetDatabase.AddObjectToAsset(color, profile); AssetDatabase.AddObjectToAsset(tone, profile);
            foreach (Camera camera in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
                camera.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            EditorUtility.SetDirty(profile);
            DynamicGI.UpdateEnvironment();
        }

        private static void ViewWastelandVillage(bool close = false)
        {
            if (SceneView.lastActiveSceneView == null) return;
            SceneView.lastActiveSceneView.sceneLighting = true;
            SceneView.lastActiveSceneView.showGrid = false;
            SceneView.lastActiveSceneView.drawGizmos = false;
            SceneView.lastActiveSceneView.LookAt(new Vector3(148, 3, 751), Quaternion.Euler(close ? 17 : 26, -28, 0), close ? 38f : 118f);
            Selection.activeGameObject = null;
            SceneView.RepaintAll();
        }
    }
}
