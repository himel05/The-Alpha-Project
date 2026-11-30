using System;
using System.Collections.Generic;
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
        private const string StylePath = "Assets/Environment/WastelandVillage";
        private const string StyleGroup = "09 Wasteland Village Details";
        private static readonly string[] StylePrefabs = {
            "Assets/ModularLowpolyStreetsFree/Prefabs/Roads/Road_1_line.prefab",
            "Assets/LowpolyStreetPack/Prefabs/StreetProps/TraficLights/LampPost_A.prefab",
            "Assets/LowpolyStreetPack/Prefabs/StreetProps/Powerpoles/Powerpole_A_A.prefab",
            "Assets/LowpolyStreetPack/Prefabs/StreetProps/Signs/StreetSigns/StreetSign_A.prefab",
            "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/Classic Car_9.prefab",
            "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/N Van_10.prefab",
            "Assets/ithappy/Apocalypse_Free/Prefabs/Props/Concrete_Fence.prefab"
        };
        private static void AuditWastelandStyle()
        {
            var report = new StringBuilder();
            report.AppendLine("Fog=" + RenderSettings.fog + " ambient=" + RenderSettings.ambientMode + " sky=" + RenderSettings.skybox);
            foreach (Light light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                report.AppendLine("LIGHT " + light.name + " " + light.type + " intensity=" + light.intensity + " rotation=" + light.transform.eulerAngles);
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                report.AppendLine("TERRAIN " + terrain.name + " material=" + AssetDatabase.GetAssetPath(terrain.materialTemplate) + " trees=" + terrain.terrainData.treeInstanceCount);
                foreach (TerrainLayer layer in terrain.terrainData.terrainLayers)
                    report.AppendLine("LAYER " + AssetDatabase.GetAssetPath(layer) + " texture=" + AssetDatabase.GetAssetPath(layer.diffuseTexture));
            }
            foreach (string path in StylePrefabs)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) { report.AppendLine("MISSING " + path); continue; }
                var instance = UnityEngine.Object.Instantiate(prefab);
                instance.transform.position = Vector3.zero;
                Bounds bounds = CombinedBounds(instance);
                report.AppendLine("PREFAB " + path + " bounds=" + bounds + " rotation=" + instance.transform.eulerAngles);
                foreach (Renderer r in instance.GetComponentsInChildren<Renderer>())
                    report.AppendLine("  R " + r.name + " materials=" + string.Join(",", r.sharedMaterials.Select(m => m == null ? "null" : m.name + "(" + m.shader.name + ")")));
                if (path.Contains("Road_1_line"))
                {
                    var mesh = instance.GetComponent<MeshFilter>().sharedMesh;
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    {
                        Vector2[] uv = mesh.GetIndices(sub).Select(i => mesh.uv[i]).ToArray();
                        report.AppendLine(" SUB " + sub + " UV=" + uv.Min(v => v.x) + ".." + uv.Max(v => v.x) + "," + uv.Min(v => v.y) + ".." + uv.Max(v => v.y));
                    }
                }
                UnityEngine.Object.DestroyImmediate(instance);
            }
            Directory.CreateDirectory("Tools/RoadsideBuildings");
            File.WriteAllText("Tools/RoadsideBuildings/style-audit.txt", report.ToString());
        }
    }
}
