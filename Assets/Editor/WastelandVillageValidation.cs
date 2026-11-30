using System;
using System.IO;
using System.Linq;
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
        private static void PolishWastelandVillage()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open ExplorationBlockout in edit mode.");
            GameObject details = GameObject.Find(StyleGroup);
            if (details == null) throw new InvalidOperationException("Apply the village style first.");

            // Keep distant dust, but retain readable shapes and the original atlas colours.
            RenderSettings.ambientSkyColor = new Color(.62f, .65f, .66f);
            RenderSettings.ambientEquatorColor = new Color(.48f, .46f, .41f);
            RenderSettings.ambientGroundColor = new Color(.28f, .27f, .24f);
            RenderSettings.fogColor = new Color(.60f, .60f, .55f);
            Light sun = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None)
                .FirstOrDefault(l => l.type == LightType.Directional);
            if (sun != null)
            {
                sun.color = new Color(1f, .94f, .83f);
                sun.intensity = 1.65f;
                sun.transform.rotation = Quaternion.Euler(42, 325, 0);
            }
            Material sky = RenderSettings.skybox;
            if (sky != null && AssetDatabase.GetAssetPath(sky).StartsWith(StylePath))
            {
                if (sky.HasProperty("_SkyTint")) sky.SetColor("_SkyTint", new Color(.45f, .52f, .59f));
                if (sky.HasProperty("_AtmosphereThickness")) sky.SetFloat("_AtmosphereThickness", 1.1f);
                if (sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", 1.1f);
                EditorUtility.SetDirty(sky);
            }
            VolumeProfile profile = details.GetComponent<Volume>().sharedProfile;
            if (profile.TryGet(out ColorAdjustments color))
            {
                color.saturation.Override(-22f);
                color.postExposure.Override(.15f);
                EditorUtility.SetDirty(color);
            }
            foreach (Behaviour behaviour in details.GetComponentsInChildren<Behaviour>(true))
                if (PrefabUtility.IsPartOfPrefabInstance(behaviour))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(behaviour);
            foreach (Rigidbody body in details.GetComponentsInChildren<Rigidbody>(true))
                if (PrefabUtility.IsPartOfPrefabInstance(body))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(body);
            DynamicGI.UpdateEnvironment();

            var report = new StringBuilder("Final wasteland village validation\n");
            int houses = GameObject.Find(RootName).transform.Cast<Transform>().Sum(d => d.childCount);
            int ruins = GameObject.Find(RuinsRoot).transform.Cast<Transform>().Sum(d => d.childCount);
            if (houses != 41 || ruins != 16) throw new InvalidOperationException("Unexpected building count.");
            report.AppendLine("PASS: 41 permanent houses and 16 ruined buildings preserved.");
            Renderer[] markers = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Renderer>(true))
                .Where(r => r.name == "area" || r.name == "area (1)" || r.name == "gunner settlement area").ToArray();
            if (markers.Length != 3 || markers.Any(r => r.enabled || r.GetComponents<Collider>().Any(c => c.enabled)))
                throw new InvalidOperationException("An area marker is still visible or collidable.");
            report.AppendLine("PASS: 3 reference markers retained with rendering and collision disabled.");

            SplineRoadNetwork network = UnityEngine.Object.FindFirstObjectByType<SplineRoadNetwork>();
            SplineContainer container = network.GetComponent<SplineContainer>();
            network.Rebuild();
            Mesh mesh = network.GetComponent<MeshFilter>().sharedMesh;
            MeshCollider collider = network.GetComponent<MeshCollider>();
            if (mesh == null || mesh != collider.sharedMesh || !collider.enabled || container.Splines.Count != 26)
                throw new InvalidOperationException("Road mesh or collision is missing.");
            if (mesh.vertices.Any(v => !float.IsFinite(v.x) || !float.IsFinite(v.y) || !float.IsFinite(v.z)) ||
                mesh.uv.Any(v => !float.IsFinite(v.x) || !float.IsFinite(v.y)))
                throw new InvalidOperationException("Invalid road coordinates.");
            Physics.SyncTransforms();
            int samples = 0;
            for (int i = 0; i < container.Splines.Count; i++)
            {
                if (container.Splines[i].GetLength() < .1f) continue;
                foreach (float t in new[] { .1f, .3f, .5f, .7f, .9f })
                {
                    Vector3 point = container.transform.TransformPoint((Vector3)container.Splines[i].EvaluatePosition(t));
                    if (!collider.Raycast(new Ray(point + Vector3.up * 1000f, Vector3.down), out RaycastHit hit, 2000f))
                        throw new InvalidOperationException("Road collision gap at spline " + i + " t=" + t);
                    samples++;
                }
            }
            report.AppendLine("PASS: imported road mesh rebuilt with finite positions/UVs; " + samples + " road collider raycasts passed.");
            Renderer[] renderers = details.GetComponentsInChildren<Renderer>(true);
            if (renderers.Any(r => r.sharedMaterials.Any(m => m == null || m.shader == null || !m.shader.isSupported)))
                throw new InvalidOperationException("Missing or unsupported street material.");
            report.AppendLine("PASS: all added street assets use supported materials.");
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Scene save failed.");
            report.AppendLine("PASS: scene and material assets saved.");
            File.WriteAllText("Tools/RoadsideBuildings/style-final-validation.txt", report.ToString());
            ViewWastelandVillage(true);
            Debug.Log("Wasteland village final validation passed.");
        }
    }
}
