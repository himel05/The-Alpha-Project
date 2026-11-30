using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace AlphaProject.EditorTools
{
    /// <summary>
    /// Flips the main sun (Directional Light) so light comes from the opposite side.
    /// Rotates 180 degrees around world up, so the sun's elevation stays the same.
    /// Menu: Alpha Project/Lighting/Sun/*
    /// Remote trigger: write "flip", "revert" or "report" (one per line) to Temp/SunDirection.job.
    /// Reports go to Tools/SunDirection/.
    /// </summary>
    [InitializeOnLoad]
    public static class SunDirectionTool
    {
        const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
        const string JobPath = "Temp/SunDirection.job";
        const string ReportDir = "Tools/SunDirection";
        const string OriginalFile = "Tools/SunDirection/original-rotation.txt";

        static double nextPoll;

        static SunDirectionTool()
        {
            EditorApplication.update += Poll;
        }

        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < nextPoll) return;
            nextPoll = EditorApplication.timeSinceStartup + 1.0;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            if (!File.Exists(JobPath)) return;

            string[] lines;
            try { lines = File.ReadAllLines(JobPath); File.Delete(JobPath); }
            catch { return; }

            foreach (var raw in lines)
            {
                var cmd = raw.Trim().ToLowerInvariant();
                if (cmd.Length == 0) continue;
                try
                {
                    switch (cmd)
                    {
                        case "flip": Flip(); break;
                        case "revert": Revert(); break;
                        case "report": Report("report"); break;
                        default: WriteReport("unknown-command", "Unknown command: " + cmd); break;
                    }
                }
                catch (Exception e)
                {
                    WriteReport("error", cmd + " failed: " + e);
                }
            }
        }

        [MenuItem("Alpha Project/Lighting/Sun/Flip Sun Direction (180)")]
        public static void Flip()
        {
            var scene = EnsureScene();
            var sun = FindSun(scene);
            if (sun == null) { WriteReport("flip", "No directional light found in " + ScenePath); return; }

            BackupScene();
            Directory.CreateDirectory(ReportDir);
            if (!File.Exists(OriginalFile))
            {
                var e = sun.transform.rotation.eulerAngles;
                File.WriteAllText(OriginalFile, Path(sun.transform) + "\n" + e.x + " " + e.y + " " + e.z + "\n");
            }

            var before = sun.transform.rotation.eulerAngles;
            Undo.RecordObject(sun.transform, "Flip Sun Direction");
            sun.transform.rotation = Quaternion.AngleAxis(180f, Vector3.up) * sun.transform.rotation;
            EditorUtility.SetDirty(sun.transform);
            if (RenderSettings.sun == null) RenderSettings.sun = sun;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            DynamicGI.UpdateEnvironment();

            Report("flip", "Rotated '" + Path(sun.transform) + "' from " + before + " to " + sun.transform.rotation.eulerAngles);
        }

        [MenuItem("Alpha Project/Lighting/Sun/Revert Sun Direction")]
        public static void Revert()
        {
            if (!File.Exists(OriginalFile)) { WriteReport("revert", "No saved original rotation."); return; }
            var scene = EnsureScene();
            var sun = FindSun(scene);
            if (sun == null) { WriteReport("revert", "No directional light found."); return; }
            var parts = File.ReadAllLines(OriginalFile)[1].Split(' ');
            var e = new Vector3(float.Parse(parts[0]), float.Parse(parts[1]), float.Parse(parts[2]));
            Undo.RecordObject(sun.transform, "Revert Sun Direction");
            sun.transform.rotation = Quaternion.Euler(e);
            EditorUtility.SetDirty(sun.transform);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            DynamicGI.UpdateEnvironment();
            Report("revert", "Restored rotation " + e);
        }

        [MenuItem("Alpha Project/Lighting/Sun/Write Lighting Report")]
        public static void ReportMenu() { Report("report"); }

        static Scene EnsureScene()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path == ScenePath) return scene;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.path == ScenePath && s.isLoaded) return s;
            }
            if (scene.isDirty) EditorSceneManager.SaveScene(scene);
            return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        static Light FindSun(Scene scene)
        {
            if (RenderSettings.sun != null && RenderSettings.sun.type == LightType.Directional && RenderSettings.sun.gameObject.scene == scene)
                return RenderSettings.sun;
            return scene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<Light>(true))
                .Where(l => l.type == LightType.Directional)
                .OrderByDescending(l => l.gameObject.activeInHierarchy && l.enabled)
                .ThenByDescending(l => l.intensity)
                .FirstOrDefault();
        }

        static void BackupScene()
        {
            var dir = "Backups/SunDirection_" + DateTime.Now.ToString("yyyy-MM-dd");
            Directory.CreateDirectory(dir);
            var dst = dir + "/ExplorationBlockout.unity";
            if (!File.Exists(dst)) File.Copy(ScenePath, dst);
        }

        static void Report(string tag, string head = null)
        {
            var sb = new StringBuilder();
            if (head != null) sb.AppendLine(head);
            var scene = SceneManager.GetActiveScene();
            sb.AppendLine("Active scene: " + scene.path);
            sb.AppendLine("RenderSettings.sun: " + (RenderSettings.sun ? Path(RenderSettings.sun.transform) : "(none)"));
            foreach (var l in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).Where(l => l.type == LightType.Directional))
                sb.AppendLine("Directional: " + Path(l.transform) + " euler=" + l.transform.rotation.eulerAngles + " intensity=" + l.intensity + " shadows=" + l.shadows + " mode=" + l.lightmapBakeType + " active=" + l.isActiveAndEnabled);
            var sky = RenderSettings.skybox;
            sb.AppendLine("Skybox: " + (sky ? sky.name + " shader=" + sky.shader.name : "(none)"));
            if (sky && sky.HasProperty("_SunDirection")) sb.AppendLine("  skybox _SunDirection=" + sky.GetVector("_SunDirection"));
            if (sky && sky.HasProperty("_Rotation")) sb.AppendLine("  skybox _Rotation=" + sky.GetFloat("_Rotation"));
            sb.AppendLine("Ambient mode: " + RenderSettings.ambientMode + " intensity=" + RenderSettings.ambientIntensity);
            sb.AppendLine("Reflection mode: " + RenderSettings.defaultReflectionMode);
            sb.AppendLine("Fog: " + RenderSettings.fog + " " + RenderSettings.fogMode + " " + RenderSettings.fogStartDistance + "-" + RenderSettings.fogEndDistance);
            sb.AppendLine("Lightmaps in scene: " + LightmapSettings.lightmaps.Length);
            if (Lightmapping.TryGetLightingSettings(out var ls) && ls)
                sb.AppendLine("Lighting settings: " + AssetDatabase.GetAssetPath(ls) + " baked GI=" + ls.bakedGI + " realtime GI=" + ls.realtimeGI + " autoGenerate=" + Lightmapping.giWorkflowMode);
            else sb.AppendLine("Lighting settings: (none)");
            var rp = GraphicsSettings.currentRenderPipeline;
            sb.AppendLine("Render pipeline: " + (rp ? rp.name : "(built-in)") + " (quality: " + QualitySettings.names[QualitySettings.GetQualityLevel()] + ")");
            var probes = UnityEngine.Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            sb.AppendLine("Reflection probes: " + probes.Length + " (baked: " + probes.Count(p => p.mode == ReflectionProbeMode.Baked) + ")");
            WriteReport(tag, sb.ToString());
        }

        static void WriteReport(string tag, string text)
        {
            Directory.CreateDirectory(ReportDir);
            File.WriteAllText(ReportDir + "/" + tag + ".txt", DateTime.Now.ToString("s") + "\n" + text);
            Debug.Log("[SunDirection] " + tag + ": " + text);
        }

        static string Path(Transform t)
        {
            return t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
        }
    }
}
