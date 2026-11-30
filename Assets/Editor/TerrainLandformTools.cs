using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlphaProject.Editor
{
    public static partial class TerrainLandformTools
    {
        internal const string Output = "Tools/TerrainLandforms";

        internal static Terrain[] GetTerrains()
        {
            if (SceneManager.GetActiveScene().path != PostApocalypticTerrainPainter.ScenePath)
                throw new InvalidOperationException("Open ExplorationBlockout first.");
            return SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Terrain>())
                .Where(t => t.isActiveAndEnabled && t.terrainData != null)
                .OrderBy(t => t.transform.position.x).ThenBy(t => t.transform.position.z).ToArray();
        }

        [MenuItem("Alpha Project/Terrain/Inspect Landforms")]
        public static void Inspect()
        {
            Directory.CreateDirectory(Output + "/Source");
            var report = new StringBuilder();
            foreach (Terrain terrain in GetTerrains())
            {
                TerrainData data = terrain.terrainData;
                int n = data.heightmapResolution;
                float[,] heights = data.GetHeights(0, 0, n, n);
                string id = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(data));
                string sourcePath = Output + "/Source/" + id + ".f32";
                if (!File.Exists(sourcePath))
                {
                    byte[] bytes = new byte[heights.Length * sizeof(float)];
                    Buffer.BlockCopy(heights, 0, bytes, 0, bytes.Length);
                    File.WriteAllBytes(sourcePath, bytes);
                }
                float min = float.MaxValue, max = 0, steepest = 0, average = 0;
                Vector3 summit = Vector3.zero;
                int[] bins = new int[7];
                float[] thresholds = { 1f, 5f, 15f, 40f, 80f, 150f };
                for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    float h = heights[z, x] * data.size.y + terrain.transform.position.y;
                    if (h > max) { max = h; summit = terrain.transform.position + new Vector3((float)x / (n - 1) * data.size.x, h, (float)z / (n - 1) * data.size.z); }
                    min = Mathf.Min(min, h); average += h;
                    int bin = 0; while (bin < thresholds.Length && h > thresholds[bin]) bin++; bins[bin]++;
                    if (x % 4 == 0 && z % 4 == 0) steepest = Mathf.Max(steepest, data.GetSteepness((float)x / (n - 1), (float)z / (n - 1)));
                }
                report.AppendLine(terrain.name + " | guid=" + id + " | origin=" + terrain.transform.position + " | size=" + data.size + " | resolution=" + n);
                report.AppendLine("min=" + min + " max=" + max + " mean=" + average / heights.Length + " steepest=" + steepest + " summit=" + summit);
                report.AppendLine("height bins <=1,<=5,<=15,<=40,<=80,<=150,>150: " + string.Join(",", bins));
            }
            File.WriteAllText(Output + "/source-audit.txt", report.ToString());
            Debug.Log("Terrain height source captured: " + Output + "/source-audit.txt");
        }
    }
}
