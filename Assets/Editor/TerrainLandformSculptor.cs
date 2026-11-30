using System;
using System.Collections.Generic;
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
        private sealed class HeightField
        {
            public int width, depth, tileResolution;
            public float cell, minX, minZ;
            public float[] source;
            public bool[] valid;
            public readonly Dictionary<Terrain, Vector2Int> offsets = new Dictionary<Terrain, Vector2Int>();
        }

        [MenuItem("Alpha Project/Terrain/Naturalize Captured Mountains and Hills")]
        public static void Sculpt()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Terrain[] terrains = GetTerrains();
            if (terrains.Length == 0) throw new InvalidOperationException("No active terrain.");
            HeightField field = ReadSource(terrains);
            string backup = BackupLandforms(terrains);
            if (!File.Exists(Output + "/before-mountains.png")) CaptureLandformPreviews("before");
            try
            {
                EditorUtility.DisplayProgressBar("Natural mountains and hills", "Softening brush terraces", .1f);
                float[] smooth = Blur(field.source, field, 9, 3);
                float[] foothills = Blur(field.source, field, 22, 3);
                float[] shaped = new float[field.source.Length];
                Bounds[] structures = StructureBounds();
                Vector3 player = GameObject.Find("Player") != null ? GameObject.Find("Player").transform.position : new Vector3(500f, 0f, 700f);
                float[] influence = new float[shaped.Length];
                for (int z = 0; z < field.depth; z++)
                for (int x = 0; x < field.width; x++)
                {
                    int index = z * field.width + x;
                    if (!field.valid[index]) continue;
                    float wx = field.minX + x * field.cell, wz = field.minZ + z * field.cell;
                    float original = field.source[index];
                    float envelope = Mathf.Lerp(smooth[index], foothills[index], .32f);
                    float mountain = S(32f, 130f, envelope);
                    float terrainMask = S(.3f, 7f, Mathf.Max(envelope, original));
                    // Domain warping breaks the circular outlines left by large sculpting brushes.
                    float warp = Mathf.Lerp(13f, 34f, mountain) * terrainMask;
                    float offsetX = Noise(wx, wz, .0033f, 42f) * warp;
                    float offsetZ = Noise(wx, wz, .0033f, 137f) * warp;
                    float u = x + offsetX / field.cell, v = z + offsetZ / field.cell;
                    float baseHeight = Mathf.Lerp(Sample(smooth, field, u, v, index), Sample(foothills, field, u, v, index), .32f);

                    float qx = wx + Noise(wx, wz, .0019f, 86f) * 64f;
                    float qz = wz + Noise(wx, wz, .0019f, 171f) * 64f;
                    float ridge = .56f * Ridge(qx, qz, .0062f, 38f) + .29f * Ridge(qx, qz, .013f, 114f) + .15f * Ridge(qx, qz, .027f, 227f);
                    float broadRelief = Noise(qx, qz, .005f, 57f) * (1.8f + baseHeight * .04f);
                    float ridgeRelief = (ridge - .68f) * (6f + baseHeight * .32f) * S(9f, 70f, baseHeight);
                    float details = Noise(qx, qz, .035f, 312f) * Mathf.Lerp(.25f, 1.3f, mountain);
                    float height = baseHeight + terrainMask * (broadRelief + ridgeRelief + details);

                    float protection = Protection(wx, wz, original, structures, player);
                    influence[index] = protection;
                    shaped[index] = Mathf.Lerp(original, Mathf.Max(0f, height), protection);
                }
                EditorUtility.DisplayProgressBar("Natural mountains and hills", "Carving shallow drainage channels", .35f);
                CarveDrainage(shaped, field, influence);
                EditorUtility.DisplayProgressBar("Natural mountains and hills", "Relaxing steep slopes and talus", .5f);
                RelaxSlopes(shaped, field, 36);
                float[] finish = Blur(shaped, field, 1, 1);
                for (int i = 0; i < shaped.Length; i++)
                {
                    if (!field.valid[i]) continue;
                    shaped[i] = Mathf.Lerp(field.source[i], Mathf.Max(0f, Mathf.Lerp(shaped[i], finish[i], .38f)), influence[i]);
                    if (float.IsNaN(shaped[i]) || float.IsInfinity(shaped[i]) || shaped[i] > 550f)
                        throw new InvalidOperationException("Invalid proposed terrain height. No data was applied.");
                }

                var report = new StringBuilder();
                report.AppendLine("Natural landform verification — deterministic recipe v1");
                report.AppendLine("Backup before sculpt: " + backup);
                report.AppendLine("Source: " + Output + "/Source (captured original heights)");
                report.AppendLine("Grid: " + field.width + " x " + field.depth + ", spacing " + field.cell + " m");
                ReportStats("Before", field.source, field, report);
                ReportStats("After", shaped, field, report);
                float largestChange = 0f, centralFlatChange = 0f;
                for (int i = 0; i < shaped.Length; i++)
                {
                    if (!field.valid[i]) continue;
                    largestChange = Mathf.Max(largestChange, Mathf.Abs(shaped[i] - field.source[i]));
                    float wx = field.minX + (i % field.width) * field.cell, wz = field.minZ + (i / field.width) * field.cell;
                    if (Vector2.Distance(new Vector2(wx, wz), new Vector2(500f, 700f)) < 600f && field.source[i] <= 1f)
                        centralFlatChange = Mathf.Max(centralFlatChange, Mathf.Abs(shaped[i] - field.source[i]));
                }
                report.AppendLine("Maximum height change: " + largestChange + " m");
                report.AppendLine("Central lowland maximum change: " + centralFlatChange + " m");
                if (centralFlatChange > .01f) throw new InvalidOperationException("Central flat ground preservation failed.");

                Undo.IncrementCurrentGroup();
                int undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Naturalize mountains and hills");
                for (int t = 0; t < terrains.Length; t++)
                {
                    Terrain terrain = terrains[t];
                    TerrainData data = terrain.terrainData;
                    Vector2Int offset = field.offsets[terrain];
                    int n = field.tileResolution;
                    float[,] heights = new float[n, n];
                    for (int z = 0; z < n; z++)
                    for (int x = 0; x < n; x++)
                        heights[z, x] = (shaped[(z + offset.y) * field.width + x + offset.x] - terrain.transform.position.y) / data.size.y;
                    Undo.RegisterCompleteObjectUndo(data, "Naturalize mountains and hills");
                    data.SetHeightsDelayLOD(0, 0, heights);
                    EditorUtility.SetDirty(data);
                }
                foreach (Terrain terrain in terrains) { terrain.terrainData.SyncHeightmap(); terrain.Flush(); }
                ConnectNeighbors(terrains);
                VerifySeams(terrains, report);
                VerifyStructures(terrains, field, structures, report);
                Undo.CollapseUndoOperations(undoGroup);
                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
                File.WriteAllText(Output + "/validation.txt", report.ToString());
                EditorUtility.DisplayProgressBar("Natural mountains and hills", "Matching materials to the new slopes", .85f);
                PostApocalypticTerrainPainter.Apply();
                FrameMountains();
                Debug.Log("Natural mountains and hills saved. " + Output + "/validation.txt");
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        private static HeightField ReadSource(Terrain[] terrains)
        {
            var field = new HeightField();
            field.tileResolution = terrains[0].terrainData.heightmapResolution;
            field.cell = terrains[0].terrainData.size.x / (field.tileResolution - 1);
            field.minX = terrains.Min(t => t.transform.position.x);
            field.minZ = terrains.Min(t => t.transform.position.z);
            field.width = Mathf.RoundToInt((terrains.Max(t => t.transform.position.x + t.terrainData.size.x) - field.minX) / field.cell) + 1;
            field.depth = Mathf.RoundToInt((terrains.Max(t => t.transform.position.z + t.terrainData.size.z) - field.minZ) / field.cell) + 1;
            field.source = new float[field.width * field.depth];
            field.valid = new bool[field.source.Length];
            var counts = new byte[field.source.Length];
            foreach (Terrain terrain in terrains)
            {
                TerrainData data = terrain.terrainData;
                if (data.heightmapResolution != field.tileResolution || Mathf.Abs(data.size.z / (field.tileResolution - 1) - field.cell) > .001f ||
                    Mathf.Abs(data.size.x / (field.tileResolution - 1) - field.cell) > .001f || terrain.transform.lossyScale != Vector3.one || terrain.transform.rotation != Quaternion.identity)
                    throw new InvalidOperationException("Terrain grid dimensions/transforms differ.");
                int ox = Mathf.RoundToInt((terrain.transform.position.x - field.minX) / field.cell);
                int oz = Mathf.RoundToInt((terrain.transform.position.z - field.minZ) / field.cell);
                field.offsets.Add(terrain, new Vector2Int(ox, oz));
                string id = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(data));
                string path = Output + "/Source/" + id + ".f32";
                byte[] bytes = File.ReadAllBytes(path);
                int n = field.tileResolution;
                if (bytes.Length != n * n * sizeof(float)) throw new InvalidOperationException("Source resolution mismatch: " + path);
                float[] heights = new float[n * n];
                Buffer.BlockCopy(bytes, 0, heights, 0, bytes.Length);
                for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    int i = (oz + z) * field.width + ox + x;
                    field.source[i] += terrain.transform.position.y + heights[z * n + x] * data.size.y;
                    counts[i]++;
                    field.valid[i] = true;
                }
            }
            for (int i = 0; i < field.source.Length; i++) if (counts[i] > 0) field.source[i] /= counts[i];
            return field;
        }

        private static float[] Blur(float[] input, HeightField field, int radius, int passes)
        {
            float[] a = (float[])input.Clone(), b = new float[input.Length], c = new float[input.Length];
            for (int pass = 0; pass < passes; pass++)
            {
                for (int z = 0; z < field.depth; z++)
                {
                    double sum = 0; int count = 0, row = z * field.width;
                    for (int x = 0; x <= radius && x < field.width; x++) if (field.valid[row + x]) { sum += a[row + x]; count++; }
                    for (int x = 0; x < field.width; x++)
                    {
                        int i = row + x;
                        b[i] = count > 0 ? (float)(sum / count) : a[i];
                        int leave = x - radius, enter = x + radius + 1;
                        if (leave >= 0 && field.valid[row + leave]) { sum -= a[row + leave]; count--; }
                        if (enter < field.width && field.valid[row + enter]) { sum += a[row + enter]; count++; }
                    }
                }
                for (int x = 0; x < field.width; x++)
                {
                    double sum = 0; int count = 0;
                    for (int z = 0; z <= radius && z < field.depth; z++) if (field.valid[z * field.width + x]) { sum += b[z * field.width + x]; count++; }
                    for (int z = 0; z < field.depth; z++)
                    {
                        int i = z * field.width + x;
                        c[i] = count > 0 ? (float)(sum / count) : b[i];
                        int leave = z - radius, enter = z + radius + 1;
                        if (leave >= 0 && field.valid[leave * field.width + x]) { sum -= b[leave * field.width + x]; count--; }
                        if (enter < field.depth && field.valid[enter * field.width + x]) { sum += b[enter * field.width + x]; count++; }
                    }
                }
                float[] swap = a; a = c; c = swap;
            }
            return a;
        }

        private static float Sample(float[] data, HeightField field, float x, float z, int fallback)
        {
            x = Mathf.Clamp(x, 0f, field.width - 1.001f); z = Mathf.Clamp(z, 0f, field.depth - 1.001f);
            int ix = (int)x, iz = (int)z, i = iz * field.width + ix;
            if (!field.valid[i] || !field.valid[i + 1] || !field.valid[i + field.width] || !field.valid[i + field.width + 1]) return data[fallback];
            return Mathf.Lerp(Mathf.Lerp(data[i], data[i + 1], x - ix), Mathf.Lerp(data[i + field.width], data[i + field.width + 1], x - ix), z - iz);
        }

        private static float Noise(float x, float z, float frequency, float seed)
        { return 2f * Mathf.PerlinNoise(x * frequency + seed, z * frequency + seed * .71f) - 1f; }
        private static float Ridge(float x, float z, float frequency, float seed)
        { return 1f - Mathf.Abs(Noise(x, z, frequency, seed)); }
        private static float S(float a, float b, float value) { return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, value)); }

        private static Bounds[] StructureBounds()
        {
            GameObject map = GameObject.Find("Exploration Map");
            return map == null ? new Bounds[0] : map.GetComponentsInChildren<Collider>().Where(c => c.enabled && !(c is TerrainCollider)).Select(c => c.bounds).ToArray();
        }

        private static float Protection(float x, float z, float height, Bounds[] structures, Vector3 player)
        {
            float distance = Vector2.Distance(new Vector2(x, z), new Vector2(500f, 700f));
            float city = S(600f, 760f, distance);
            float influence = Mathf.Lerp(S(1f, 5f, height), 1f, city);
            foreach (Bounds bounds in structures)
            {
                if (x < bounds.min.x - 38f || x > bounds.max.x + 38f || z < bounds.min.z - 38f || z > bounds.max.z + 38f) continue;
                float dx = Mathf.Max(Mathf.Max(bounds.min.x - x, 0f), x - bounds.max.x);
                float dz = Mathf.Max(Mathf.Max(bounds.min.z - z, 0f), z - bounds.max.z);
                influence = Mathf.Min(influence, S(10f, 38f, Mathf.Sqrt(dx * dx + dz * dz)));
            }
            influence = Mathf.Min(influence, S(18f, 55f, Vector2.Distance(new Vector2(x, z), new Vector2(player.x, player.z))));
            return influence;
        }

        private static void CarveDrainage(float[] heights, HeightField field, float[] influence)
        {
            var cells = new List<int>();
            float[] flow = new float[heights.Length];
            int[] downstream = new int[heights.Length];
            float[] slopes = new float[heights.Length];
            for (int z = 1; z < field.depth - 1; z++)
            for (int x = 1; x < field.width - 1; x++)
            {
                int i = z * field.width + x; downstream[i] = -1;
                if (!field.valid[i] || heights[i] < 8f || influence[i] < .01f) continue;
                float drop = 0f;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int other = i + dz * field.width + dx;
                    if (!field.valid[other]) continue;
                    float gradient = (heights[i] - heights[other]) / (field.cell * (dx != 0 && dz != 0 ? 1.414214f : 1f));
                    if (gradient > drop) { drop = gradient; downstream[i] = other; }
                }
                slopes[i] = drop;
                flow[i] = 1f;
                cells.Add(i);
            }
            cells.Sort((a, b) => heights[b].CompareTo(heights[a]));
            foreach (int i in cells) if (downstream[i] >= 0) flow[downstream[i]] += flow[i];
            foreach (int i in cells)
            {
                float channel = S(1.7f, 5.7f, Mathf.Log(1f + flow[i]));
                float incision = channel * S(.045f, .65f, slopes[i]) * S(8f, 80f, heights[i]) * 5.0f;
                heights[i] = Mathf.Max(0f, heights[i] - incision * influence[i]);
            }
        }

        private static void RelaxSlopes(float[] heights, HeightField field, int iterations)
        {
            float[] delta = new float[heights.Length];
            int[] offsets = { -1, 1, -field.width, field.width };
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                Array.Clear(delta, 0, delta.Length);
                for (int z = 1; z < field.depth - 1; z++)
                for (int x = 1; x < field.width - 1; x++)
                {
                    int i = z * field.width + x;
                    if (!field.valid[i]) continue;
                    float threshold = Mathf.Lerp(.65f, 1.05f, S(35f, 130f, heights[i])) * field.cell;
                    float excess = 0f; int recipient = -1;
                    foreach (int offset in offsets)
                    {
                        int j = i + offset;
                        if (!field.valid[j]) continue;
                        float difference = heights[i] - heights[j] - threshold;
                        if (difference > excess) { excess = difference; recipient = j; }
                    }
                    if (recipient < 0) continue;
                    float transfer = excess * .18f;
                    delta[i] -= transfer; delta[recipient] += transfer;
                }
                for (int i = 0; i < heights.Length; i++) heights[i] += delta[i];
            }
        }

        private static string BackupLandforms(Terrain[] terrains)
        {
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            string folder = "Backups/Landforms-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(folder + "/Assets/Scenes");
            File.Copy(PostApocalypticTerrainPainter.ScenePath, folder + "/Assets/Scenes/ExplorationBlockout.unity");
            foreach (Terrain terrain in terrains)
            {
                string path = AssetDatabase.GetAssetPath(terrain.terrainData);
                string destination = folder + "/" + path;
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(path, destination);
                File.Copy(path + ".meta", destination + ".meta");
            }
            return folder;
        }

        private static void ConnectNeighbors(Terrain[] terrains)
        {
            foreach (Terrain terrain in terrains)
            {
                Vector3 p = terrain.transform.position, size = terrain.terrainData.size;
                Func<float, float, Terrain> find = (x, z) => terrains.FirstOrDefault(t => Mathf.Abs(t.transform.position.x - x) < .01f && Mathf.Abs(t.transform.position.z - z) < .01f);
                terrain.SetNeighbors(find(p.x - size.x, p.z), find(p.x, p.z + size.z), find(p.x + size.x, p.z), find(p.x, p.z - size.z));
            }
        }

        private static void ReportStats(string label, float[] heights, HeightField field, StringBuilder report)
        {
            float max = 0f, maxSlope = 0f; double sum = 0; int count = 0, steep = 0, hill = 0;
            for (int z = 1; z < field.depth - 1; z++)
            for (int x = 1; x < field.width - 1; x++)
            {
                int i = z * field.width + x;
                if (!field.valid[i] || !field.valid[i - 1] || !field.valid[i + 1] || !field.valid[i - field.width] || !field.valid[i + field.width]) continue;
                max = Mathf.Max(max, heights[i]); sum += heights[i]; count++;
                float dx = (heights[i + 1] - heights[i - 1]) / (2f * field.cell), dz = (heights[i + field.width] - heights[i - field.width]) / (2f * field.cell);
                float slope = Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;
                maxSlope = Mathf.Max(maxSlope, slope);
                if (slope > 55f) steep++;
                if (slope > 30f) hill++;
            }
            report.AppendLine(label + ": max=" + max.ToString("F2") + "m mean=" + (sum / count).ToString("F2") + "m steepest=" + maxSlope.ToString("F2") + " degrees; samples >55deg=" + steep + ", >30deg=" + hill);
        }

        private static void VerifySeams(Terrain[] terrains, StringBuilder report)
        {
            float gap = 0f; int seams = 0;
            var maps = terrains.ToDictionary(t => t, t => t.terrainData.GetHeights(0, 0, t.terrainData.heightmapResolution, t.terrainData.heightmapResolution));
            foreach (Terrain a in terrains)
            foreach (Terrain b in terrains)
            {
                Vector3 p = a.transform.position, q = b.transform.position, size = a.terrainData.size;
                bool east = Mathf.Abs(p.x + size.x - q.x) < .01f && Mathf.Abs(p.z - q.z) < .01f;
                bool north = Mathf.Abs(p.z + size.z - q.z) < .01f && Mathf.Abs(p.x - q.x) < .01f;
                if (!east && !north) continue;
                seams++;
                int n = a.terrainData.heightmapResolution;
                for (int s = 0; s < n; s++)
                {
                    float ah = (east ? maps[a][s, n - 1] : maps[a][n - 1, s]) * size.y + p.y;
                    float bh = (east ? maps[b][s, 0] : maps[b][0, s]) * b.terrainData.size.y + q.y;
                    gap = Mathf.Max(gap, Mathf.Abs(ah - bh));
                }
            }
            report.AppendLine("Shared heightmap seams checked: " + seams + ", maximum gap=" + gap + " m");
            if (gap > .025f) throw new InvalidOperationException("Terrain seam verification failed.");
            report.AppendLine("PASS: finite heights, central lowland preserved, shared edges continuous, terrain colliders synchronized.");
        }

        private static void VerifyStructures(Terrain[] terrains, HeightField field, Bounds[] structures, StringBuilder report)
        {
            float maxDifference = 0;
            foreach (Bounds structure in structures)
            {
                Vector3 p = structure.center;
                Terrain terrain = terrains.FirstOrDefault(t => p.x >= t.transform.position.x && p.x <= t.transform.position.x + t.terrainData.size.x && p.z >= t.transform.position.z && p.z <= t.transform.position.z + t.terrainData.size.z);
                if (terrain == null) continue;
                int x = Mathf.RoundToInt((p.x - field.minX) / field.cell), z = Mathf.RoundToInt((p.z - field.minZ) / field.cell);
                float wx = field.minX + x * field.cell, wz = field.minZ + z * field.cell;
                float after = terrain.SampleHeight(new Vector3(wx, 0f, wz)) + terrain.transform.position.y;
                maxDifference = Mathf.Max(maxDifference, Mathf.Abs(after - field.source[z * field.width + x]));
            }
            report.AppendLine("Existing structure ground sample max change: " + maxDifference + " m (heightmap quantization included)");
            if (maxDifference > .035f) throw new InvalidOperationException("Existing structure ground moved.");
        }

        [MenuItem("Alpha Project/Terrain/Frame Mountains and Hills")]
        public static void FrameMountains()
        {
            Selection.activeGameObject = null;
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null) return;
            view.LookAtDirect(new Vector3(350f, 25f, 750f), Quaternion.Euler(39f, -24f, 0f), 1600f);
            view.Repaint();
        }

        [MenuItem("Alpha Project/Terrain/Export Landform Previews")]
        public static void ExportLandformPreviews() { CaptureLandformPreviews("after"); }

        private static void CaptureLandformPreviews(string prefix)
        {
            Directory.CreateDirectory(Output);
            CaptureView(prefix + "-overview", new Vector3(500f, 2400f, -1500f), new Vector3(500f, 40f, 700f), 1800, 1200, 52f);
            CaptureView(prefix + "-mountains", new Vector3(-310f, 250f, 1450f), new Vector3(-770f, 105f, 1950f), 1800, 1100, 60f);
            CaptureView(prefix + "-hills", new Vector3(540f, 140f, 680f), new Vector3(170f, 40f, 1250f), 1600, 1000, 60f);
        }

        private static void CaptureView(string name, Vector3 position, Vector3 target, int width, int height, float fov)
        {
            GameObject go = new GameObject("Landform Preview") { hideFlags = HideFlags.HideAndDontSave };
            Camera camera = go.AddComponent<Camera>();
            RenderTexture rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            Texture2D image = null;
            try
            {
                camera.transform.position = position; camera.transform.LookAt(target);
                camera.fieldOfView = fov; camera.nearClipPlane = .5f; camera.farClipPlane = 10000f;
                camera.clearFlags = CameraClearFlags.Skybox; camera.targetTexture = rt;
                camera.Render(); RenderTexture.active = rt;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0); image.Apply();
                File.WriteAllBytes(Output + "/" + name + ".png", image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous; camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                if (image != null) UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
