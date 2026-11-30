using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace AlphaProject.Editor
{
    /// <summary>
    /// Road dressing for ExplorationBlockout: removes the generated road damage quads
    /// (the flat rectangles drawn over the asphalt) and dresses every road shoulder with
    /// near-future ruin props (lamps, power poles, signs, abandoned vehicles, checkpoints,
    /// debris and overgrowth). Nothing is placed on the driving surface.
    /// Remote trigger: write commands (one per line) to Temp/RoadDressing.job.
    /// Commands: audit, fix-damage, restore-damage, dress, remove, shots [tag].
    /// </summary>
    public static class RoadDressing
    {
        private const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
        private const string JobFile = "Temp/RoadDressing.job";
        private const string ReportFolder = "Tools/RoadDressing";
        private const string RootName = "13 Road Dressing";
        private const string MaterialFolder = "Assets/Environment/RoadDressing/Materials";
        private static readonly string[] Known = { "audit", "fix-damage", "restore-damage", "dress", "remove", "shots", "sidewalk-skirts", "remove-skirts" };
        private static string backupPath;

        // Prefabs ---------------------------------------------------------------------------
        private const string Street = "Assets/LowpolyStreetPack/Prefabs/StreetProps/";
        private static readonly string[] Lamps = { Street + "TraficLights/LampPost_A.prefab", Street + "TraficLights/LampPost_B.prefab" };
        private static readonly string[] Poles = { Street + "Powerpoles/Powerpole_A_A.prefab", Street + "Powerpoles/Powerpole_B_A.prefab" };
        private static readonly string[] Signs = {
            Street + "Signs/StreetSigns/StreetSign_A.prefab", Street + "Signs/StreetSigns/StreetSign_B.prefab",
            Street + "Signs/StreetSigns/StreetSign_C.prefab", Street + "Signs/StreetSigns/StreetSign_D.prefab",
            Street + "Signs/StreetSigns/StreetSign_E.prefab", Street + "Signs/StreetSigns/StreetSign_F.prefab" };
        private static readonly string[] Blocks = { Street + "RoadBlocks/RoadBlock_A.prefab", Street + "RoadBlocks/RoadBlock_B.prefab",
            Street + "RoadBlocks/RoadBlock_C.prefab", Street + "RoadBlocks/RoadBlock_D.prefab" };
        private static readonly string[] Cones = { Street + "RoadBlocks/RoadCone_A.prefab", Street + "RoadBlocks/RoadCone_B.prefab" };
        private static readonly string[] Bushes = {
            "Assets/LowpolyStreetPack/Prefabs/Foliage/Bushes/Bush_A.prefab", "Assets/LowpolyStreetPack/Prefabs/Foliage/Bushes/Bush_C.prefab",
            "Assets/LowpolyStreetPack/Prefabs/Foliage/Bushes/Bush_D.prefab" };
        private static readonly string[] Cars = {
            "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/Classic Car_9.prefab",
            "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/N Van_10.prefab",
            "Assets/ithappy/Apocalypse_Free/Prefabs/Props/Apocalypse_Car_01.prefab" };
        private const string Barrier = "Assets/ithappy/Apocalypse_Free/Prefabs/Environment/Road_Barrier_01.prefab";
        private const string Shield = "Assets/ithappy/Apocalypse_Free/Prefabs/Props/Signs_Shield.prefab";
        private const string Canister = "Assets/ithappy/Apocalypse_Free/Prefabs/Props/Fuel_Canister.prefab";
        private const string Fence = "Assets/ithappy/Apocalypse_Free/Prefabs/Props/Concrete_Fence.prefab";
        private const string FuseBox = Street + "FuseBox/FuseBox.prefab";
        private const string Hydrant = Street + "Hidrant/Hidrant.prefab";

        private enum Kind { Lamp, Pole, Sign, Block, Cone, Bush, Car, Barrier, Shield, Canister, Fence, FuseBox, Hydrant }

        // Target sizes (metres). Chosen by eye for the low-poly scale of the scene.
        private static float TargetHeight(Kind k) => k switch
        {
            Kind.Lamp => 6.5f, Kind.Pole => 9f, Kind.Sign => 2.7f, Kind.Block => .95f, Kind.Cone => .7f,
            Kind.Bush => 1.1f, Kind.Barrier => 1.1f, Kind.Shield => 1.7f, Kind.Canister => .5f, Kind.Fence => 2f,
            Kind.FuseBox => 1.4f, Kind.Hydrant => .85f, _ => 0f
        };
        private const float CarLength = 4.6f;

        private static (string label, Color tint) Style(Kind k) => k switch
        {
            Kind.Lamp or Kind.Pole or Kind.FuseBox or Kind.Hydrant => ("RustedStreet", new Color(.62f, .58f, .49f)),
            Kind.Sign or Kind.Shield => ("FadedSigns", new Color(.72f, .66f, .54f)),
            Kind.Car => ("RustedVehicle", new Color(.53f, .39f, .27f)),
            Kind.Block or Kind.Fence or Kind.Barrier => ("WeatheredConcrete", new Color(.64f, .62f, .53f)),
            Kind.Bush => ("DormantFoliage", new Color(.65f, .59f, .43f)),
            Kind.Cone => ("FadedCones", new Color(.78f, .6f, .48f)),
            _ => ("RustedStreet", new Color(.6f, .5f, .4f))
        };

        private static bool Solid(Kind k) => k != Kind.Bush && k != Kind.Cone && k != Kind.Canister;

        // Job processing --------------------------------------------------------------------
        [InitializeOnLoadMethod]
        private static void Init() { EditorApplication.update += Process; }

        private static void Process()
        {
            if (!File.Exists(JobFile) || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode) return;
            string[] commands;
            try
            {
                commands = File.ReadAllLines(JobFile).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                if (commands.Any(c => Array.IndexOf(Known, c.Split(' ')[0]) < 0)) return;
                File.Delete(JobFile);
            }
            catch (IOException) { return; }
            Directory.CreateDirectory(ReportFolder);
            foreach (string command in commands)
            {
                try
                {
                    File.WriteAllText(ReportFolder + "/last-command.txt", command + " started " + DateTime.Now.ToString("s"));
                    Run(command);
                    File.AppendAllText(ReportFolder + "/last-command.txt", "\nfinished " + DateTime.Now.ToString("s"));
                }
                catch (Exception e)
                {
                    File.WriteAllText(ReportFolder + "/error.txt", DateTime.Now.ToString("s") + " " + command + "\n" + e);
                    Debug.LogException(e);
                }
            }
        }

        private static void Run(string command)
        {
            string[] parts = command.Split(' ');
            switch (parts[0])
            {
                case "audit": Audit(); break;
                case "fix-damage": FixDamage(); break;
                case "restore-damage": RestoreDamage(); break;
                case "dress": Dress(); break;
                case "remove": Remove(); break;
                case "shots": Shots(parts.Length > 1 ? parts[1] : "view"); break;
                case "sidewalk-skirts": SidewalkSkirts(); break;
                case "remove-skirts": RemoveSkirts(); break;
            }
        }

        [MenuItem("Alpha Project/Environment/Road Dressing/Remove Broken Road Patches")]
        public static void FixDamage()
        {
            Scene scene = RequireScene();
            var network = Network();
            var so = new SerializedObject(network);
            var damage = so.FindProperty("damageMaterial");
            var cracks = so.FindProperty("crackMaterials");
            var report = new StringBuilder();
            var original = new List<string>();
            if (damage.objectReferenceValue != null) original.Add("damage " + AssetDatabase.GetAssetPath(damage.objectReferenceValue));
            for (int i = 0; i < cracks.arraySize; i++)
                if (cracks.GetArrayElementAtIndex(i).objectReferenceValue != null)
                    original.Add("crack " + AssetDatabase.GetAssetPath(cracks.GetArrayElementAtIndex(i).objectReferenceValue));
            if (original.Count == 0) { report.AppendLine("Road damage materials were already empty."); }
            else
            {
                Backup(scene);
                File.WriteAllLines(ReportFolder + "/damage-original.txt", original);
                damage.objectReferenceValue = null;
                cracks.arraySize = 0;
                so.ApplyModifiedProperties();
                network.enabled = false; network.enabled = true; // rebuild now: destroys the generated patch object
                report.AppendLine("Cleared road damage materials (" + original.Count + "): " + string.Join(", ", original));
            }
            Save(scene, "fix-damage.txt", report);
        }

        [MenuItem("Alpha Project/Environment/Road Dressing/Restore Broken Road Patches")]
        public static void RestoreDamage()
        {
            Scene scene = RequireScene();
            string file = ReportFolder + "/damage-original.txt";
            if (!File.Exists(file)) throw new FileNotFoundException(file);
            var network = Network();
            var so = new SerializedObject(network);
            var cracks = so.FindProperty("crackMaterials");
            cracks.arraySize = 0;
            foreach (string line in File.ReadAllLines(file))
            {
                string[] p = line.Split(new[] { ' ' }, 2);
                var m = AssetDatabase.LoadAssetAtPath<Material>(p[1]);
                if (p[0] == "damage") so.FindProperty("damageMaterial").objectReferenceValue = m;
                else { cracks.arraySize++; cracks.GetArrayElementAtIndex(cracks.arraySize - 1).objectReferenceValue = m; }
            }
            so.ApplyModifiedProperties();
            network.enabled = false; network.enabled = true;
            Save(scene, "restore-damage.txt", new StringBuilder("Restored damage materials from " + file));
        }

        [MenuItem("Alpha Project/Environment/Road Dressing/Remove Road Dressing")]
        public static void Remove()
        {
            Scene scene = RequireScene();
            GameObject root = GameObject.Find(RootName);
            if (root == null) return;
            Backup(scene);
            Object.DestroyImmediate(root);
            Save(scene, "remove.txt", new StringBuilder("Removed " + RootName + "\nBackup: " + backupPath));
        }

        // Audit -----------------------------------------------------------------------------
        public static void Audit()
        {
            RequireScene();
            var network = Network();
            var container = network.GetComponent<SplineContainer>();
            var so = new SerializedObject(network);
            var widths = so.FindProperty("splineWidths");
            var report = new StringBuilder();
            report.AppendLine("Network " + network.name + " pos=" + network.transform.position + " rot=" + network.transform.eulerAngles + " scale=" + network.transform.lossyScale);
            var mats = new List<Material>();
            if (so.FindProperty("damageMaterial").objectReferenceValue is Material dm) mats.Add(dm);
            var cracks = so.FindProperty("crackMaterials");
            for (int i = 0; i < cracks.arraySize; i++) if (cracks.GetArrayElementAtIndex(i).objectReferenceValue is Material cm) mats.Add(cm);
            foreach (Material m in mats)
            {
                Texture t = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.mainTexture;
                string tp = t == null ? "none" : AssetDatabase.GetAssetPath(t);
                var importer = t == null ? null : AssetImporter.GetAtPath(tp) as TextureImporter;
                report.AppendLine("DAMAGE MAT " + AssetDatabase.GetAssetPath(m) + " shader=" + m.shader.name +
                    " surface=" + (m.HasProperty("_Surface") ? m.GetFloat("_Surface").ToString() : "?") +
                    " queue=" + m.renderQueue + " alphaClip=" + (m.HasProperty("_AlphaClip") ? m.GetFloat("_AlphaClip").ToString() : "?") +
                    " color=" + (m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor").ToString() : "?") +
                    " tex=" + tp + " alphaIsTransparency=" + (importer != null && importer.alphaIsTransparency) +
                    " hasAlpha=" + (importer != null && importer.DoesSourceTextureHaveAlpha()));
            }
            var damageChild = network.transform.Find("Generated Road Damage");
            report.AppendLine("Generated damage object present: " + (damageChild != null));
            float total = 0;
            for (int i = 0; i < container.Splines.Count; i++)
            {
                float length = container.Splines[i].GetLength();
                total += length;
                float w = i < widths.arraySize ? widths.GetArrayElementAtIndex(i).floatValue : so.FindProperty("roadWidth").floatValue;
                Vector3 a = container.transform.TransformPoint((Vector3)container.Splines[i].EvaluatePosition(0));
                Vector3 b = container.transform.TransformPoint((Vector3)container.Splines[i].EvaluatePosition(1));
                report.AppendLine("SPLINE " + i + " len=" + length.ToString("F0") + " width=" + w + " start=" + a.ToString("F0") + " end=" + b.ToString("F0"));
            }
            report.AppendLine("Total road length " + total.ToString("F0") + " m");
            var settlement = GameObject.Find("main settlement");
            report.AppendLine("main settlement at " + (settlement == null ? "missing" : settlement.transform.position.ToString("F0")));
            foreach (var go in SceneManager.GetActiveScene().GetRootGameObjects()) report.AppendLine("ROOT " + go.name);
            foreach (string path in Lamps.Concat(Poles).Concat(Signs).Concat(Blocks).Concat(Cones).Concat(Bushes).Concat(Cars)
                .Concat(new[] { Barrier, Shield, Canister, Fence, FuseBox, Hydrant }))
                report.AppendLine((AssetDatabase.LoadAssetAtPath<GameObject>(path) == null ? "MISSING " : "ok ") + path);
            Directory.CreateDirectory(ReportFolder);
            File.WriteAllText(ReportFolder + "/audit.txt", report.ToString());
        }

        // Dressing --------------------------------------------------------------------------
        private struct Seg { public Vector2 a, b; public float r; public int spline; }

        private sealed class Ctx
        {
            public SplineContainer container;
            public float[] widths;
            public List<Seg> segs = new List<Seg>();
            public Dictionary<Vector2Int, List<int>> segHash = new Dictionary<Vector2Int, List<int>>();
            public Dictionary<Vector2Int, List<Vector2>> trees = new Dictionary<Vector2Int, List<Vector2>>();
            public Dictionary<Vector2Int, List<(Bounds b, string who)>> occupied = new Dictionary<Vector2Int, List<(Bounds b, string who)>>();
            public HashSet<Collider> ignore = new HashSet<Collider>();
            public Vector3 settlement;
            public bool hasSettlement;
            public Transform root;
            public Dictionary<Kind, Transform> groups = new Dictionary<Kind, Transform>();
            public Dictionary<Kind, int> counts = new Dictionary<Kind, int>();
            public int rejected;
            public Dictionary<string, string> scales = new Dictionary<string, string>();
            public Dictionary<string, int> reasons = new Dictionary<string, int>();
        }

        private const float Cell = 16f;
        private static Vector2Int Key(Vector2 p) => new Vector2Int(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell));

        [MenuItem("Alpha Project/Environment/Road Dressing/Dress Roads")]
        public static void Dress()
        {
            Scene scene = RequireScene();
            Backup(scene);
            var old = GameObject.Find(RootName);
            if (old != null) Object.DestroyImmediate(old);
            Directory.CreateDirectory(MaterialFolder);
            AssetDatabase.Refresh();
            var ctx = Prepare();
            var report = new StringBuilder();
            try
            {
                for (int i = 0; i < ctx.container.Splines.Count; i++)
                {
                    EditorUtility.DisplayProgressBar("Road dressing", "Spline " + i, i / (float)ctx.container.Splines.Count);
                    DressSpline(ctx, i, report);
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
            foreach (var pair in ctx.counts.OrderBy(p => p.Key.ToString())) report.AppendLine(pair.Key + ": " + pair.Value);
            report.AppendLine("Rejected placements: " + ctx.rejected + " (" + string.Join(", ", ctx.reasons.Select(r => r.Key + "=" + r.Value)) + ")");
            foreach (var pair in ctx.scales) report.AppendLine("scale " + pair.Value + " " + pair.Key);
            report.AppendLine("Backup: " + backupPath);
            Save(scene, "dress.txt", report);
        }

        private static Ctx Prepare()
        {
            var ctx = new Ctx();
            var network = Network();
            ctx.container = network.GetComponent<SplineContainer>();
            var so = new SerializedObject(network);
            var widths = so.FindProperty("splineWidths");
            float defaultWidth = so.FindProperty("roadWidth").floatValue;
            ctx.widths = new float[ctx.container.Splines.Count];
            for (int i = 0; i < ctx.widths.Length; i++)
                ctx.widths[i] = i < widths.arraySize ? widths.GetArrayElementAtIndex(i).floatValue : defaultWidth;
            for (int i = 0; i < ctx.container.Splines.Count; i++)
            {
                Spline spline = ctx.container.Splines[i];
                int steps = Mathf.Clamp(Mathf.CeilToInt(spline.GetLength() / 3f), 8, 2000);
                Vector3 prev = ctx.container.transform.TransformPoint((Vector3)spline.EvaluatePosition(0));
                for (int s = 1; s <= steps; s++)
                {
                    Vector3 cur = ctx.container.transform.TransformPoint((Vector3)spline.EvaluatePosition(s / (float)steps));
                    var seg = new Seg { a = new Vector2(prev.x, prev.z), b = new Vector2(cur.x, cur.z), r = ctx.widths[i] * .5f, spline = i };
                    int id = ctx.segs.Count; ctx.segs.Add(seg);
                    Vector2 min = Vector2.Min(seg.a, seg.b) - Vector2.one * (seg.r + 2), max = Vector2.Max(seg.a, seg.b) + Vector2.one * (seg.r + 2);
                    for (int x = Mathf.FloorToInt(min.x / Cell); x <= Mathf.FloorToInt(max.x / Cell); x++)
                        for (int y = Mathf.FloorToInt(min.y / Cell); y <= Mathf.FloorToInt(max.y / Cell); y++)
                        {
                            var k = new Vector2Int(x, y);
                            if (!ctx.segHash.TryGetValue(k, out var list)) ctx.segHash[k] = list = new List<int>();
                            list.Add(id);
                        }
                    prev = cur;
                }
            }
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                TerrainData data = terrain.terrainData;
                Vector3 origin = terrain.transform.position;
                foreach (TreeInstance tree in data.treeInstances)
                {
                    Vector2 p = new Vector2(origin.x + tree.position.x * data.size.x, origin.z + tree.position.z * data.size.z);
                    if (!ctx.trees.TryGetValue(Key(p), out var list)) ctx.trees[Key(p)] = list = new List<Vector2>();
                    list.Add(p);
                }
                foreach (var c in terrain.GetComponents<Collider>()) ctx.ignore.Add(c);
            }
            foreach (var c in network.GetComponentsInChildren<Collider>(true)) ctx.ignore.Add(c);
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || r is ParticleSystemRenderer || r.transform.IsChildOf(network.transform)) continue;
                Bounds b = r.bounds;
                // Very large meshes (combined sidewalks, terrain-sized helpers, area markers) are not obstacles.
                if (b.size.x > 40f || b.size.z > 40f) continue;
                AddOccupied(ctx, b, r.transform.root.name);
            }
            var settlement = GameObject.Find("main settlement");
            if (settlement != null) { ctx.settlement = settlement.transform.position; ctx.hasSettlement = true; }
            ctx.root = new GameObject(RootName).transform;
            Physics.SyncTransforms();
            return ctx;
        }

        private static void AddOccupied(Ctx ctx, Bounds b, string who)
        {
            for (int x = Mathf.FloorToInt(b.min.x / Cell); x <= Mathf.FloorToInt(b.max.x / Cell); x++)
                for (int y = Mathf.FloorToInt(b.min.z / Cell); y <= Mathf.FloorToInt(b.max.z / Cell); y++)
                {
                    var k = new Vector2Int(x, y);
                    if (!ctx.occupied.TryGetValue(k, out var list)) ctx.occupied[k] = list = new List<(Bounds b, string who)>();
                    list.Add((b, who));
                }
        }

        private static string Occupied(Ctx ctx, Vector2 p, float radius)
        {
            List<(Bounds b, string who)> list;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    var k = Key(p) + new Vector2Int(dx, dy);
                    if (!ctx.occupied.TryGetValue(k, out list)) continue;
                    foreach (var (b, who) in list)
                        if (p.x > b.min.x - radius && p.x < b.max.x + radius && p.y > b.min.z - radius && p.y < b.max.z + radius) return who;
                }
            return null;
        }

        // Distance from a point to the nearest road edge (negative = on the asphalt).
        private static float RoadClearance(Ctx ctx, Vector2 p)
        {
            float best = float.MaxValue;
            if (!ctx.segHash.TryGetValue(Key(p), out var list)) return best;
            foreach (int id in list)
            {
                Seg s = ctx.segs[id];
                Vector2 line = s.b - s.a;
                float t = line.sqrMagnitude < .0001f ? 0 : Mathf.Clamp01(Vector2.Dot(p - s.a, line) / line.sqrMagnitude);
                best = Mathf.Min(best, Vector2.Distance(p, s.a + line * t) - s.r);
            }
            return best;
        }

        private static bool NearTree(Ctx ctx, Vector2 p, float radius)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (ctx.trees.TryGetValue(Key(p) + new Vector2Int(dx, dy), out var list))
                        foreach (Vector2 t in list) if ((t - p).sqrMagnitude < radius * radius) return true;
            return false;
        }

        private static Vector3 RoadPoint(Ctx ctx, int index, float distance, out Vector3 right, out Vector3 forward)
        {
            Spline spline = ctx.container.Splines[index];
            float length = spline.GetLength();
            float t = Mathf.Clamp01(distance / length);
            Vector3 point = ctx.container.transform.TransformPoint((Vector3)spline.EvaluatePosition(t));
            Vector3 a = ctx.container.transform.TransformPoint((Vector3)spline.EvaluatePosition(Mathf.Max(0, t - .002f)));
            Vector3 b = ctx.container.transform.TransformPoint((Vector3)spline.EvaluatePosition(Mathf.Min(1, t + .002f)));
            forward = b - a; forward.y = 0; forward.Normalize();
            right = Vector3.Cross(Vector3.up, forward).normalized;
            return point;
        }

        private static void DressSpline(Ctx ctx, int index, StringBuilder report)
        {
            Spline spline = ctx.container.Splines[index];
            float length = spline.GetLength();
            if (length < 25f) return;
            float half = ctx.widths[index] * .5f;
            var rng = new Random(9001 + index * 131);
            bool village = ctx.widths[index] < 7.5f; // narrow lanes run between houses
            int before = ctx.counts.Values.Sum();

            // Utility line: power poles on one side of long roads, lamps (some dead or leaning) on village lanes.
            float poleSide = rng.Next(2) == 0 ? 1 : -1;
            for (float d = 14f + (float)rng.NextDouble() * 10f; d < length - 10f; d += village ? 38f + (float)rng.NextDouble() * 14f : 46f + (float)rng.NextDouble() * 12f)
            {
                if (rng.NextDouble() < .14) continue; // missing (fallen) pole
                Kind kind = village ? Kind.Lamp : Kind.Pole;
                float side = village ? (rng.Next(2) == 0 ? 1 : -1) : poleSide;
                float lean = rng.NextDouble() < .25 ? 6f + (float)rng.NextDouble() * 10f : (float)rng.NextDouble() * 2.5f;
                Place(ctx, kind, Pick(kind == Kind.Lamp ? Lamps : Poles, rng), index, d, side, half + 2.2f + (float)rng.NextDouble() * .8f,
                    side > 0 ? 180f : 0f, lean, rng);
            }

            // Road signs facing traffic, a few knocked over.
            for (float d = 30f + (float)rng.NextDouble() * 40f; d < length - 15f; d += 110f + (float)rng.NextDouble() * 80f)
            {
                float side = rng.Next(2) == 0 ? 1 : -1;
                float lean = rng.NextDouble() < .3 ? 10f + (float)rng.NextDouble() * 18f : (float)rng.NextDouble() * 4f;
                Place(ctx, Kind.Sign, Pick(Signs, rng), index, d, side, half + 1.6f, side > 0 ? 0f : 180f, lean, rng);
            }

            // Shoulder debris clusters and overgrowth: cones, fallen barriers, fuel cans, bushes.
            for (float d = 18f + (float)rng.NextDouble() * 20f; d < length - 10f; d += 26f + (float)rng.NextDouble() * 30f)
            {
                float side = rng.Next(2) == 0 ? 1 : -1;
                int pieces = 1 + rng.Next(3);
                for (int k = 0; k < pieces; k++)
                {
                    double roll = rng.NextDouble();
                    Kind kind = roll < .42 ? Kind.Bush : roll < .62 ? Kind.Cone : roll < .76 ? Kind.Canister : roll < .9 ? Kind.Block : Kind.FuseBox;
                    if (village && kind == Kind.Block) kind = Kind.Hydrant;
                    string path = kind switch
                    {
                        Kind.Bush => Pick(Bushes, rng), Kind.Cone => Pick(Cones, rng), Kind.Canister => Canister,
                        Kind.Block => Pick(Blocks, rng), Kind.Hydrant => Hydrant, _ => FuseBox
                    };
                    float off = half + .9f + (float)rng.NextDouble() * 3f;
                    float yaw = (float)rng.NextDouble() * 360f;
                    float tilt = kind == Kind.Cone && rng.NextDouble() < .5 ? 80f : (float)rng.NextDouble() * 5f; // knocked-over cones
                    if (kind == Kind.FuseBox || kind == Kind.Hydrant) yaw = side > 0 ? 180f : 0f;
                    Place(ctx, kind, path, index, d + k * 1.7f, side, off, yaw, tilt, rng);
                }
            }

            // Abandoned vehicles pushed onto the shoulder (none inside the settlement).
            for (float d = 60f + (float)rng.NextDouble() * 60f; d < length - 20f; d += 150f + (float)rng.NextDouble() * 110f)
            {
                float side = rng.Next(2) == 0 ? 1 : -1;
                float yaw = (rng.Next(2) == 0 ? 0f : 180f) + (float)(rng.NextDouble() * 2 - 1) * 28f;
                Place(ctx, Kind.Car, Pick(Cars, rng), index, d, side, half + 3.2f + (float)rng.NextDouble() * 1.5f, yaw, 2f + (float)rng.NextDouble() * 5f, rng, settlementClear: 70f);
            }

            // Ruined checkpoint on long roads: concrete blocks, barrier, warning shield and cones on both shoulders.
            if (!village && length > 260f)
            {
                float d = length * (.35f + (float)rng.NextDouble() * .3f);
                Vector3 c = RoadPoint(ctx, index, d, out _, out _);
                if (!ctx.hasSettlement || Vector2.Distance(new Vector2(c.x, c.z), new Vector2(ctx.settlement.x, ctx.settlement.z)) > 90f)
                {
                    foreach (float side in new[] { -1f, 1f })
                    {
                        Place(ctx, Kind.Block, Blocks[0], index, d - 2.2f, side, half + 1.1f, 0f, 1f, rng);
                        Place(ctx, Kind.Block, Blocks[1], index, d + 2.2f, side, half + 1.1f, 8f, 3f, rng);
                        Place(ctx, Kind.Barrier, Barrier, index, d, side, half + 2.8f, 90f + (float)rng.NextDouble() * 20f, 4f, rng);
                        Place(ctx, Kind.Cone, Cones[0], index, d - 5f, side, half + .9f, 0f, 0f, rng);
                    }
                    Place(ctx, Kind.Shield, Shield, index, d - 9f, 1f, half + 1.8f, 180f, 6f, rng);
                    Place(ctx, Kind.Fence, Fence, index, d + 6f, -1f, half + 4.5f, 0f, 2f, rng);
                    report.AppendLine("Checkpoint on spline " + index + " at " + c.ToString("F0"));
                }
            }
            report.AppendLine("Spline " + index + " (" + length.ToString("F0") + "m): " + (ctx.counts.Values.Sum() - before) + " props");
        }

        private static string Pick(string[] list, Random rng) => list[rng.Next(list.Length)];

        private static Transform Group(Ctx ctx, Kind kind)
        {
            if (ctx.groups.TryGetValue(kind, out var t)) return t;
            string name = kind switch
            {
                Kind.Lamp => "Street Lamps", Kind.Pole => "Power Poles", Kind.Sign => "Road Signs", Kind.Car => "Abandoned Vehicles",
                Kind.Bush => "Overgrowth", Kind.Block or Kind.Barrier or Kind.Shield or Kind.Fence => "Checkpoints and Barriers",
                _ => "Shoulder Debris"
            };
            var existing = ctx.root.Find(name);
            t = existing != null ? existing : new GameObject(name).transform;
            t.SetParent(ctx.root, false);
            ctx.groups[kind] = t;
            return t;
        }

        private static void Place(Ctx ctx, Kind kind, string path, int spline, float distance, float side, float offset,
            float yawOffset, float tilt, Random rng, float settlementClear = 0f)
        {
            float length = ctx.container.Splines[spline].GetLength();
            if (distance < 2f || distance > length - 2f) return;
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (source == null) { ctx.rejected++; return; }
            Vector3 center = RoadPoint(ctx, spline, distance, out Vector3 right, out Vector3 forward);
            Vector3 pos = center + right * side * offset;
            Vector2 p = new Vector2(pos.x, pos.z);
            if (settlementClear > 0 && ctx.hasSettlement && Vector2.Distance(p, new Vector2(ctx.settlement.x, ctx.settlement.z)) < settlementClear) { ctx.rejected++; return; }

            // Instantiate, normalise size, then test the real footprint.
            var wrapper = new GameObject(kind + " " + (ctx.counts.TryGetValue(kind, out int n) ? n + 1 : 1));
            wrapper.transform.SetParent(Group(ctx, kind), false);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(source, wrapper.transform);
            model.transform.localPosition = Vector3.zero; // keep the prefab's own rotation (street pack models are Z-up)
            var renderers = model.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) { Object.DestroyImmediate(wrapper); ctx.rejected++; return; }
            Bounds local = Combined(renderers);
            float scale = kind == Kind.Car ? CarLength / Mathf.Max(.1f, Mathf.Max(local.size.x, local.size.z)) : TargetHeight(kind) / Mathf.Max(.05f, local.size.y);
            if (kind == Kind.Bush) scale *= .7f + (float)rng.NextDouble() * .7f;
            model.transform.localPosition = -new Vector3(local.center.x, local.min.y, local.center.z);
            wrapper.transform.localScale = Vector3.one * scale;
            // Cars: orient the long axis along the road before the yaw offset.
            float baseYaw = Quaternion.LookRotation(forward).eulerAngles.y;
            if (kind == Kind.Car && local.size.x > local.size.z) baseYaw += 90f;
            Quaternion yaw = Quaternion.Euler(0, baseYaw + yawOffset, 0);
            bool tall = kind == Kind.Pole || kind == Kind.Lamp || kind == Kind.Sign;
            Vector3 tiltAxis = tall ? forward : Quaternion.Euler(0, (float)rng.NextDouble() * 360f, 0) * Vector3.forward;
            // Tall props lean away from the road so nothing hangs over the lanes.
            wrapper.transform.rotation = Quaternion.AngleAxis(tall ? -tilt * side : tilt, tiltAxis) * yaw;
            wrapper.transform.position = pos;
            Bounds world = Combined(wrapper.GetComponentsInChildren<Renderer>(true));
            float radius = Mathf.Max(world.extents.x, world.extents.z);
            float footprint = Mathf.Min(radius, kind == Kind.Pole || kind == Kind.Lamp || kind == Kind.Sign ? .6f : radius);

            string clash = null;
            if (RoadClearance(ctx, p) - footprint < .35f) clash = "road";
            else if (Occupied(ctx, p, footprint * .8f) is string who) clash = "object:" + who;
            else if (NearTree(ctx, p, footprint + (Solid(kind) ? 1.6f : .6f))) clash = "tree";
            float ground = 0f; Vector3 normal = Vector3.up;
            if (clash == null && !GroundAt(ctx, p, out ground, out normal)) clash = "ground";
            if (clash == null && Vector3.Angle(normal, Vector3.up) > 28f) clash = "slope";
            if (clash == null)
            {
                // Check the footprint corners as well, so long props never poke onto the asphalt.
                foreach (Vector2 corner in new[] { new Vector2(world.min.x, world.min.z), new Vector2(world.max.x, world.max.z),
                    new Vector2(world.min.x, world.max.z), new Vector2(world.max.x, world.min.z) })
                    if (kind != Kind.Pole && kind != Kind.Lamp && kind != Kind.Sign && RoadClearance(ctx, corner) < .2f) { clash = "road"; break; }
            }
            if (clash == null && Solid(kind))
            {
                Vector3 half = world.extents * .9f; half.y = Mathf.Max(.2f, half.y * .5f);
                foreach (Collider c in Physics.OverlapBox(new Vector3(world.center.x, ground + half.y + .3f, world.center.z), half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                    if (!ctx.ignore.Contains(c) && !c.transform.IsChildOf(wrapper.transform)) { clash = "collider"; break; }
            }
            if (clash != null)
            {
                Object.DestroyImmediate(wrapper); ctx.rejected++;
                ctx.reasons[clash] = (ctx.reasons.TryGetValue(clash, out int rc) ? rc : 0) + 1;
                return;
            }

            // Settle on the ground: grounded props follow the slope a little, tall ones stay mostly upright.
            Quaternion slope = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, normal),
                kind == Kind.Pole || kind == Kind.Lamp || kind == Kind.Sign ? .2f : .8f);
            wrapper.transform.rotation = slope * wrapper.transform.rotation;
            wrapper.transform.position = new Vector3(pos.x, ground, pos.z);
            // Ground against the lowest renderer point, then sink slightly so tilted props never float.
            float sink = kind == Kind.Car ? .12f : kind == Kind.Pole || kind == Kind.Lamp || kind == Kind.Sign ? .25f : .04f;
            world = Combined(wrapper.GetComponentsInChildren<Renderer>(true));
            wrapper.transform.position += Vector3.up * (ground - sink - world.min.y);

            var (label, tint) = Style(kind);
            foreach (Renderer r in wrapper.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterials = r.sharedMaterials.Select(m => Restyle(m, label, tint)).ToArray();
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            }
            foreach (Behaviour b in model.GetComponentsInChildren<Behaviour>(true)) { b.enabled = false; PrefabUtility.RecordPrefabInstancePropertyModifications(b); }
            foreach (Rigidbody body in model.GetComponentsInChildren<Rigidbody>(true)) { body.isKinematic = true; PrefabUtility.RecordPrefabInstancePropertyModifications(body); }
            if (!Solid(kind))
                foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) { c.enabled = false; PrefabUtility.RecordPrefabInstancePropertyModifications(c); }
            else if (model.GetComponentsInChildren<Collider>(true).Length == 0)
            {
                var box = wrapper.AddComponent<BoxCollider>();
                Bounds lb = LocalBounds(wrapper.transform, wrapper.GetComponentsInChildren<Renderer>(true));
                if (kind == Kind.Pole || kind == Kind.Lamp || kind == Kind.Sign)
                {
                    // Only the post is solid; arms and sign plates overhang.
                    float post = .35f / scale;
                    box.center = new Vector3(0, lb.center.y, 0); box.size = new Vector3(post, lb.size.y, post);
                }
                else { box.center = lb.center; box.size = lb.size; }
            }
            foreach (Transform t in wrapper.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
            PrefabUtility.RecordPrefabInstancePropertyModifications(model.transform);
            if (!ctx.scales.ContainsKey(path)) ctx.scales[path] = scale.ToString("F2") + " native=" + local.size.ToString("F2");
            AddOccupied(ctx, world, RootName);
            ctx.counts[kind] = (ctx.counts.TryGetValue(kind, out int c0) ? c0 : 0) + 1;
        }

        private static bool GroundAt(Ctx ctx, Vector2 p, out float height, out Vector3 normal)
        {
            height = 0; normal = Vector3.up;
            Terrain terrain = null;
            foreach (Terrain t in Terrain.activeTerrains)
            {
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (p.x >= o.x && p.x <= o.x + s.x && p.y >= o.z && p.y <= o.z + s.z) { terrain = t; break; }
            }
            if (terrain == null) return false;
            height = terrain.SampleHeight(new Vector3(p.x, 0, p.y)) + terrain.transform.position.y;
            Vector3 origin = terrain.transform.position, size = terrain.terrainData.size;
            normal = terrain.terrainData.GetInterpolatedNormal((p.x - origin.x) / size.x, (p.y - origin.z) / size.z);
            // Highest collider above the terrain (e.g. old sidewalks) wins; anything else solid there means "occupied".
            var hits = Physics.RaycastAll(new Vector3(p.x, height + 30f, p.y), Vector3.down, 31f, ~0, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits.OrderByDescending(h => h.point.y))
            {
                if (hit.collider is TerrainCollider) break;
                if (hit.point.y - height > .6f) return false; // roof, wall or vehicle above the ground
                if (hit.point.y > height) { height = hit.point.y; normal = hit.normal; }
                break;
            }
            return true;
        }

        private static Material Restyle(Material source, string label, Color tint)
        {
            if (source == null) return null;
            string id = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
            if (string.IsNullOrEmpty(id)) return source;
            // Reuse the village restyles where they already exist so the palette matches.
            string shared = "Assets/Environment/WastelandVillage/Materials/" + label + "-" + id + ".mat";
            Material result = AssetDatabase.LoadAssetAtPath<Material>(shared);
            if (result != null) return result;
            string path = MaterialFolder + "/" + label + "-" + id + ".mat";
            result = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (result != null) return result;
            result = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = label + " " + source.name };
            Texture texture = source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap") : source.mainTexture;
            result.SetTexture("_BaseMap", texture);
            result.SetColor("_BaseColor", tint);
            result.SetFloat("_Smoothness", .08f);
            result.SetFloat("_Metallic", label == "RustedVehicle" ? .15f : 0f);
            AssetDatabase.CreateAsset(result, path);
            return result;
        }


        // Sidewalk side walls -----------------------------------------------------------------
        // The combined "Imported broken sidewalks" slab only kept its top (one bank was cut out of a
        // road module), so its sides were see-through. Close every open edge with a wall down into
        // the ground, drawn from both sides so it can never be back-face culled.
        private const string SidewalkName = "Imported broken sidewalks";
        private const string SkirtName = "Sidewalk side walls";
        private const string SkirtMeshPath = "Assets/Environment/RoadDressing/Meshes/Sidewalk side walls.asset";

        [MenuItem("Alpha Project/Environment/Road Dressing/Close Sidewalk Sides")]
        public static void SidewalkSkirts()
        {
            Scene scene = RequireScene();
            var sidewalk = Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None).FirstOrDefault(f => f.name == SidewalkName);
            if (sidewalk == null || sidewalk.sharedMesh == null) throw new InvalidOperationException("Sidewalk mesh not found.");
            Backup(scene);
            Mesh mesh = sidewalk.sharedMesh;
            Vector3[] verts = mesh.vertices;
            Vector2[] uvs = mesh.uv;
            var report = new StringBuilder("Sidewalk mesh: " + verts.Length + " vertices, " + mesh.subMeshCount + " submeshes\n");
            // Weld by position so module seams are not treated as open edges.
            var weld = new Dictionary<Vector3Int, int>();
            int[] id = new int[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                var k = Vector3Int.RoundToInt(verts[i] * 50f);
                if (!weld.TryGetValue(k, out int w)) weld[k] = w = i;
                id[i] = w;
            }
            var edges = new Dictionary<(int, int), (int a, int b, int count, int sub)>();
            int steep = 0, total = 0;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                int[] tris = mesh.GetTriangles(sub);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    total++;
                    Vector3 n = Vector3.Cross(verts[tris[t + 1]] - verts[tris[t]], verts[tris[t + 2]] - verts[tris[t]]);
                    if (n.sqrMagnitude > 1e-10f && Mathf.Abs(n.normalized.y) < .5f) steep++;
                    for (int e = 0; e < 3; e++)
                    {
                        int a = tris[t + e], b = tris[t + (e + 1) % 3];
                        var key = id[a] < id[b] ? (id[a], id[b]) : (id[b], id[a]);
                        edges[key] = edges.TryGetValue(key, out var old) ? (old.a, old.b, old.count + 1, old.sub) : (a, b, 1, sub);
                    }
                }
            }
            report.AppendLine("Triangles " + total + ", steep (side) triangles " + steep);
            Matrix4x4 toWorld = sidewalk.transform.localToWorldMatrix, toLocal = sidewalk.transform.worldToLocalMatrix;
            var outV = new List<Vector3>(); var outUV = new List<Vector2>(); var outT = new List<int>();
            int walls = 0;
            var samples = new List<(Vector3, Vector3)>();
            foreach (var edge in edges.Values)
            {
                if (edge.count != 1) continue;
                Vector3 a = verts[edge.a], b = verts[edge.b];
                Vector3 wa = toWorld.MultiplyPoint3x4(a), wb = toWorld.MultiplyPoint3x4(b);
                // Skip open edges that already sit at ground level (nothing to hide below them).
                float ga = TerrainHeight(wa) - .15f, gb = TerrainHeight(wb) - .15f;
                if (wa.y - ga < .05f && wb.y - gb < .05f) continue;
                Vector3 la = toLocal.MultiplyPoint3x4(new Vector3(wa.x, Mathf.Min(ga, wa.y - .05f), wa.z));
                Vector3 lb = toLocal.MultiplyPoint3x4(new Vector3(wb.x, Mathf.Min(gb, wb.y - .05f), wb.z));
                int s0 = outV.Count;
                outV.Add(a); outV.Add(b); outV.Add(lb); outV.Add(la);
                Vector2 ua = uvs.Length > edge.a ? uvs[edge.a] : Vector2.zero, ub = uvs.Length > edge.b ? uvs[edge.b] : Vector2.zero;
                outUV.Add(ua); outUV.Add(ub); outUV.Add(ub + new Vector2(0, .05f)); outUV.Add(ua + new Vector2(0, .05f));
                outT.AddRange(new[] { s0, s0 + 1, s0 + 2, s0, s0 + 2, s0 + 3 });
                // Second copy with reversed winding and its own vertices (separate normals).
                int s1 = outV.Count;
                outV.Add(a); outV.Add(b); outV.Add(lb); outV.Add(la);
                outUV.Add(ua); outUV.Add(ub); outUV.Add(ub + new Vector2(0, .05f)); outUV.Add(ua + new Vector2(0, .05f));
                outT.AddRange(new[] { s1, s1 + 2, s1 + 1, s1, s1 + 3, s1 + 2 });
                walls++;
                if (walls % 400 == 1 && samples.Count < 4) samples.Add((wa, wb));
            }
            report.AppendLine("Open edges closed with walls: " + walls);
            var skirt = new Mesh { name = SkirtName, indexFormat = IndexFormat.UInt32 };
            skirt.SetVertices(outV); skirt.SetUVs(0, outUV); skirt.SetTriangles(outT, 0);
            skirt.RecalculateNormals(); skirt.RecalculateBounds();
            Directory.CreateDirectory(Path.GetDirectoryName(SkirtMeshPath));
            AssetDatabase.Refresh();
            var existingMesh = AssetDatabase.LoadAssetAtPath<Mesh>(SkirtMeshPath);
            if (existingMesh != null) AssetDatabase.DeleteAsset(SkirtMeshPath);
            AssetDatabase.CreateAsset(skirt, SkirtMeshPath);
            Transform child = sidewalk.transform.Find(SkirtName);
            var go = child != null ? child.gameObject : new GameObject(SkirtName);
            go.transform.SetParent(sidewalk.transform, false);
            go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one;
            if (!go.TryGetComponent(out MeshFilter filter)) filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = skirt;
            if (!go.TryGetComponent(out MeshRenderer renderer)) renderer = go.AddComponent<MeshRenderer>();
            // Use the curb/side material of the sidewalk (its first submesh material).
            Material[] mats = sidewalk.GetComponent<MeshRenderer>().sharedMaterials;
            renderer.sharedMaterial = mats.Length > 1 && mats[1] != null ? mats[1] : mats[0];
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            report.AppendLine("Wall material " + renderer.sharedMaterial.name + "\nBackup: " + backupPath);
            Save(scene, "sidewalk-skirts.txt", report);
            SkirtShots(samples);
        }

        private static void SkirtShots(List<(Vector3 a, Vector3 b)> samples)
        {
            Directory.CreateDirectory(ReportFolder + "/shots");
            var go = new GameObject("Skirt Shot Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 55; cam.nearClipPlane = .05f; cam.farClipPlane = 800;
            var rt = new RenderTexture(1280, 720, 24) { antiAliasing = 4 };
            cam.targetTexture = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            int n = 0;
            try
            {
                foreach (var (a, b) in samples)
                {
                    Vector3 mid = (a + b) * .5f, along = (b - a); along.y = 0; along.Normalize();
                    Vector3 side = Vector3.Cross(Vector3.up, along);
                    foreach (float sign in new[] { 1f, -1f })
                    {
                        cam.transform.position = mid + side * sign * 3.5f + Vector3.up * 1.2f - along * 1.5f;
                        cam.transform.rotation = Quaternion.LookRotation(mid - cam.transform.position);
                        Capture(cam, rt, tex, ReportFolder + "/shots/skirt-" + (++n).ToString("00") + ".png");
                    }
                }
            }
            finally { cam.targetTexture = null; Object.DestroyImmediate(go); Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); }
        }

        [MenuItem("Alpha Project/Environment/Road Dressing/Remove Sidewalk Side Walls")]
        public static void RemoveSkirts()
        {
            Scene scene = RequireScene();
            var go = Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None).FirstOrDefault(f => f.name == SkirtName);
            if (go == null) return;
            Backup(scene);
            Object.DestroyImmediate(go.gameObject);
            Save(scene, "remove-skirts.txt", new StringBuilder("Removed " + SkirtName));
        }

        private static float TerrainHeight(Vector3 p)
        {
            foreach (Terrain t in Terrain.activeTerrains)
            {
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) return t.SampleHeight(p) + o.y;
            }
            return p.y - .3f;
        }

        // Screenshots -----------------------------------------------------------------------
        public static void Shots(string tag)
        {
            RequireScene();
            var network = Network();
            var container = network.GetComponent<SplineContainer>();
            var ctx = new Ctx { container = container };
            Directory.CreateDirectory(ReportFolder + "/shots");
            var go = new GameObject("Road Dressing Shot Camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 60; cam.farClipPlane = 1500; cam.nearClipPlane = .1f;
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            var lengths = Enumerable.Range(0, container.Splines.Count).Select(i => (i, container.Splines[i].GetLength())).OrderByDescending(x => x.Item2).ToList();
            int shot = 0;
            try
            {
                foreach (var (index, length) in lengths.Take(4))
                    foreach (float f in new[] { .3f, .65f })
                    {
                        Vector3 c = RoadPoint(ctx, index, length * f, out Vector3 right, out Vector3 forward);
                        GroundAt(ctx, new Vector2(c.x, c.z), out float g, out _);
                        // Low driver-eye view along the road, offset to one lane.
                        cam.transform.position = new Vector3(c.x, g + 2.2f, c.z) + right * 1.5f - forward * 2f;
                        cam.transform.rotation = Quaternion.LookRotation(forward * 10f + Vector3.down * 1.2f);
                        Capture(cam, rt, tex, ReportFolder + "/shots/" + tag + "-" + (++shot).ToString("00") + "-s" + index + ".png");
                        // Higher three-quarter view to show the shoulder dressing.
                        cam.transform.position = new Vector3(c.x, g + 14f, c.z) - right * 18f - forward * 10f;
                        cam.transform.rotation = Quaternion.LookRotation((c + forward * 25f) - cam.transform.position);
                        Capture(cam, rt, tex, ReportFolder + "/shots/" + tag + "-" + (++shot).ToString("00") + "-s" + index + "-high.png");
                    }
            }
            finally
            {
                cam.targetTexture = null;
                Object.DestroyImmediate(go); Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);
            }
        }

        private static void Capture(Camera cam, RenderTexture rt, Texture2D tex, string file)
        {
            cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            File.WriteAllBytes(file, tex.EncodeToPNG());
        }

        // Helpers ---------------------------------------------------------------------------
        // World bounds from mesh data: Renderer.bounds of a freshly instantiated object can be stale.
        private static Bounds Combined(Renderer[] renderers)
        {
            bool first = true; Bounds result = default;
            foreach (Renderer r in renderers)
            {
                Bounds lb; Matrix4x4 m = r.transform.localToWorldMatrix;
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) lb = mf.sharedMesh.bounds;
                else if (r is SkinnedMeshRenderer sk && sk.sharedMesh != null) lb = sk.sharedMesh.bounds;
                else { lb = r.bounds; m = Matrix4x4.identity; }
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = m.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (first) { result = new Bounds(corner, Vector3.zero); first = false; } else result.Encapsulate(corner);
                }
            }
            return result;
        }

        private static Bounds LocalBounds(Transform space, Renderer[] renderers)
        {
            bool first = true; Bounds result = default;
            foreach (Renderer r in renderers)
            {
                Bounds b = Combined(new[] { r });
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 local = space.InverseTransformPoint(corner);
                    if (first) { result = new Bounds(local, Vector3.zero); first = false; } else result.Encapsulate(local);
                }
            }
            return result;
        }

        private static SplineRoadNetwork Network()
        {
            var network = Object.FindAnyObjectByType<SplineRoadNetwork>();
            if (network == null) throw new InvalidOperationException("Spline road network is missing.");
            return network;
        }

        private static Scene RequireScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open ExplorationBlockout in edit mode first.");
            return scene;
        }

        private static void Backup(Scene scene)
        {
            if (backupPath != null && File.Exists(backupPath)) return;
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene before the backup.");
            string folder = "Backups/RoadDressing_" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(folder);
            backupPath = folder + "/ExplorationBlockout.unity";
            File.Copy(ScenePath, backupPath, true);
        }

        private static void Save(Scene scene, string reportName, StringBuilder report)
        {
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene.");
            Directory.CreateDirectory(ReportFolder);
            File.WriteAllText(ReportFolder + "/" + reportName, report.ToString());
        }
    }
}
