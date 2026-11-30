using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AlphaProject.Editor
{
    // Scrap / Wood pickups for the Ruins quest area (Exploration Map/03 Ruins) plus the
    // Small Ruined District supplies that went missing from the scene.
    // Menu: Alpha Project/Inventory/Ruins Supplies/*
    // Remote trigger: write one command per line to Temp/RuinsSupplies.job
    //   place  - back up the scene, (re)build both supply groups on the ground, save, report
    //   remove - delete both groups (backup first)
    //   scan   - only write the diagnosis (which backups still had pickups)
    // Reports: Tools/RuinsSupplies/. Backups: Backups/RuinsSupplies_<time>/.
    public static class RuinsSupplies
    {
        private const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
        private const string Request = "Temp/RuinsSupplies.job";
        private const string ReportFolder = "Tools/RuinsSupplies";
        private const string PrefabRoot = "Assets/Polygon-Lite Survival Collection/Prefabs/";
        private const string SupplyMaterialPath =
            "Assets/PrototypeMaterials/ImportedURP/e47e8f0bb92aaff4c93eedb0398a1c96_2100000.mat";
        private const string PickupGuid = "08ce208e236b31a4ab93d6a36495b303"; // InventoryPickup.cs
        private static readonly string[] Commands = { "place", "remove", "scan" };

        public const string RootName = "Inventory Pickups";
        public const string RuinsGroup = "Ruins Supplies";
        public const string DistrictGroup = "Ruined District Supplies";

        // Values below were picked by hand (not from the design doc).
        private const int RuinsScrapCount = 14;       // pickups in 03 Ruins
        private const int RuinsWoodCount = 8;
        private const int ScrapPerPickup = 2;         // 14 x 2 = 28 scrap in the ruins alone
        private const int WoodPerPickup = 3;
        private const float LootSeconds = 1.5f;       // hold-E time, same as the old supplies
        private const float RespawnSeconds = 10f * 60f; // ruins scrap/wood come back after 10 min
        private const float MinSpacing = 3.5f;
        private const float AreaPadding = 4f;          // also scatter just outside the ruin walls
        private const int Seed = 20261129;
        private const float SettlementClearRadius = 150f; // no pickups this close to "main settlement"

        private struct Spec
        {
            public string name, prefab;
            public PrototypeInventory.ItemType item;
            public int quantity;
            public float respawn;
            public float x, z;
        }

        // The 15 "Exploration Structure Supplies" from Backups/NearFutureBuildings_2026-11-28
        // (world XZ). Heights are re-found on the current ground.
        private static readonly Spec[] District =
        {
            D("Storehouse Medical Kit", "Medical_Kit", PrototypeInventory.ItemType.Medkit, 1, 251.3f, 671.5f),
            D("Workshop Woods 03", "SM_Woods_03", PrototypeInventory.ItemType.Wood, 5, 226.3f, 617.5f),
            D("Shop Bandage", "Bandage", PrototypeInventory.ItemType.Bandage, 1, 234.3f, 583.5f),
            D("Two Storey Bandage", "Bandage", PrototypeInventory.ItemType.Bandage, 1, 270.3f, 614.5f),
            D("Shop Scrap 01", "SM_Scrap_Metal_01", PrototypeInventory.ItemType.Scrap, 5, 241.3f, 578.5f),
            D("Workshop Scrap 03", "SM_Scrap_Metal_03", PrototypeInventory.ItemType.Scrap, 10, 221.3f, 610.5f),
            D("Two Storey Woods 02", "SM_Woods_02", PrototypeInventory.ItemType.Wood, 10, 273.3f, 621.5f),
            D("Storehouse Scrap 01", "SM_Scrap_Metal_01", PrototypeInventory.ItemType.Scrap, 5, 260.3f, 671.5f),
            D("Shop Medical Kit", "Medical_Kit", PrototypeInventory.ItemType.Medkit, 1, 235.3f, 578.5f),
            D("Workshop Bandage", "Bandage", PrototypeInventory.ItemType.Bandage, 1, 229.3f, 610.5f),
            D("Storehouse Woods 03", "SM_Woods_03", PrototypeInventory.ItemType.Wood, 5, 251.3f, 676.5f),
            D("Shop Woods 03", "SM_Woods_03", PrototypeInventory.ItemType.Wood, 5, 238.3f, 583.5f),
            D("Two Storey Scrap 03", "SM_Scrap_Metal_03", PrototypeInventory.ItemType.Scrap, 10, 277.3f, 621.5f),
            D("Storehouse Woods 02", "SM_Woods_02", PrototypeInventory.ItemType.Wood, 10, 256.3f, 676.5f),
            D("Two Storey Scrap 02", "SM_Scrap_Metal_02", PrototypeInventory.ItemType.Scrap, 8, 276.3f, 614.5f),
        };

        private static Spec D(string name, string prefab, PrototypeInventory.ItemType item, int qty, float x, float z)
        {
            bool material = item == PrototypeInventory.ItemType.Scrap || item == PrototypeInventory.ItemType.Wood;
            return new Spec { name = name, prefab = prefab, item = item, quantity = qty,
                respawn = material ? RespawnSeconds : 0f, x = x, z = z };
        }

        // ------------------------------------------------------------------ menu

        [MenuItem("Alpha Project/Inventory/Ruins Supplies/Place Scrap And Wood")]
        public static void PlaceMenu() => Run("place");

        [MenuItem("Alpha Project/Inventory/Ruins Supplies/Remove")]
        public static void RemoveMenu() => Run("remove");

        [MenuItem("Alpha Project/Inventory/Ruins Supplies/Diagnose Missing Pickups")]
        public static void ScanMenu() => Run("scan");

        // ------------------------------------------------------------------ remote trigger

        [InitializeOnLoadMethod]
        private static void Initialize() { EditorApplication.update += ProcessRequest; }

        private static void ProcessRequest()
        {
            if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode) return;
            string[] lines;
            try
            {
                lines = File.ReadAllLines(Request).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                if (lines.Any(c => Array.IndexOf(Commands, c.Split(' ')[0]) < 0)) return;
                File.Delete(Request);
            }
            catch (IOException) { return; }
            foreach (string command in lines) Run(command);
        }

        private static void Run(string command)
        {
            Directory.CreateDirectory(ReportFolder);
            try
            {
                File.WriteAllText(ReportFolder + "/last-command.txt", command + " started " + DateTime.Now.ToString("s"));
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    throw new InvalidOperationException("Leave Play mode first.");
                Scene scene = OpenScene();
                if (command == "place") Place(scene);
                else if (command == "remove") Remove(scene);
                else if (command == "scan") File.WriteAllText(ReportFolder + "/diagnosis.txt", Diagnose());
                File.AppendAllText(ReportFolder + "/last-command.txt", "\nfinished " + DateTime.Now.ToString("s"));
                if (File.Exists(ReportFolder + "/error.txt")) File.Delete(ReportFolder + "/error.txt");
            }
            catch (Exception e)
            {
                File.WriteAllText(ReportFolder + "/error.txt", DateTime.Now.ToString("s") + " " + command + "\n" + e);
                Debug.LogException(e);
            }
        }

        private static Scene OpenScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path == ScenePath) return scene;
            EditorSceneManager.SaveOpenScenes();
            return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        private static string Backup(Scene scene)
        {
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene before the backup.");
            string folder = "Backups/RuinsSupplies_" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(folder);
            File.Copy(ScenePath, folder + "/ExplorationBlockout.unity", true);
            return folder;
        }

        // ------------------------------------------------------------------ remove

        private static void Remove(Scene scene)
        {
            string backup = Backup(scene);
            Transform root = GameObject.Find(RootName)?.transform;
            int removed = 0;
            if (root != null)
                foreach (string group in new[] { RuinsGroup, DistrictGroup })
                {
                    Transform t = root.Find(group);
                    if (t == null) continue;
                    removed += t.GetComponentsInChildren<InventoryPickup>(true).Length;
                    Object.DestroyImmediate(t.gameObject);
                }
            if (root != null && root.childCount == 0) Object.DestroyImmediate(root.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            File.WriteAllText(ReportFolder + "/report.txt", DateTime.Now.ToString("s") + " removed " + removed +
                " pickups. Backup: " + backup);
        }

        // ------------------------------------------------------------------ place

        private sealed class Context
        {
            public readonly List<Vector3> reserved = new List<Vector3>();
            public Material material;
            public readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();
            public readonly StringBuilder log = new StringBuilder();
            public int placed, failed, settlementRemoved;
            public Transform settlement;
        }

        private static void Place(Scene scene)
        {
            string backup = Backup(scene);
            var ctx = new Context();
            ctx.material = AssetDatabase.LoadAssetAtPath<Material>(SupplyMaterialPath);
            if (ctx.material == null) throw new InvalidOperationException("Survival URP material missing: " + SupplyMaterialPath);

            Transform ruins = GameObject.Find("Exploration Map")?.transform.Find("03 Ruins");
            if (ruins == null) throw new InvalidOperationException("Exploration Map/03 Ruins missing.");

            GameObject rootObject = GameObject.Find(RootName);
            Transform root = rootObject != null ? rootObject.transform : new GameObject(RootName).transform;
            foreach (string group in new[] { RuinsGroup, DistrictGroup })
            {
                Transform old = root.Find(group);
                if (old != null) Object.DestroyImmediate(old.gameObject);
            }
            Transform ruinsGroup = NewGroup(root, RuinsGroup);
            Transform districtGroup = NewGroup(root, DistrictGroup);
            Physics.SyncTransforms();

            // User request 2026-11-29: no scrap/wood/supply pickups in the main settlement.
            Transform settlement = GameObject.Find("main settlement")?.transform;
            if (settlement != null)
                foreach (InventoryPickup p in Object.FindObjectsByType<InventoryPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    Vector3 d = p.transform.position - settlement.position;
                    if (d.x * d.x + d.z * d.z > SettlementClearRadius * SettlementClearRadius) continue;
                    ctx.log.AppendLine("Removed from main settlement: " + p.name + " (" + p.Item + ")");
                    ctx.settlementRemoved++;
                    Object.DestroyImmediate(p.gameObject);
                }
            ctx.settlement = settlement;

            // Keep away from pickups that already exist elsewhere in the scene.
            foreach (InventoryPickup p in Object.FindObjectsByType<InventoryPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                ctx.reserved.Add(p.transform.position);

            // 1) Ruins quest area.
            Bounds area = AreaBounds(ruins);
            ctx.log.AppendLine("03 Ruins bounds centre " + area.center.ToString("F1") + " size " + area.size.ToString("F1"));
            var rng = new System.Random(Seed);
            List<Vector2> candidates = Candidates(area, rng);
            string[] scrapPrefabs = { "SM_Scrap_Metal_01", "SM_Scrap_Metal_02", "SM_Scrap_Metal_03" };
            string[] woodPrefabs = { "SM_Woods_02", "SM_Woods_03" };
            var ruinSpecs = new List<Spec>();
            for (int i = 0; i < RuinsScrapCount; i++)
                ruinSpecs.Add(new Spec { name = "Ruins Scrap " + (i + 1).ToString("00"), prefab = scrapPrefabs[i % 3],
                    item = PrototypeInventory.ItemType.Scrap, quantity = ScrapPerPickup, respawn = RespawnSeconds });
            for (int i = 0; i < RuinsWoodCount; i++)
                ruinSpecs.Add(new Spec { name = "Ruins Wood " + (i + 1).ToString("00"), prefab = woodPrefabs[i % 2],
                    item = PrototypeInventory.ItemType.Wood, quantity = WoodPerPickup, respawn = RespawnSeconds });
            // Interleave scrap and wood so both spread over the whole area.
            ruinSpecs = ruinSpecs.OrderBy(s => s.item == PrototypeInventory.ItemType.Wood
                ? (int.Parse(s.name.Substring(s.name.Length - 2)) - .5f) * RuinsScrapCount / (float)RuinsWoodCount
                : int.Parse(s.name.Substring(s.name.Length - 2))).ToList();
            int cursor = 0;
            foreach (Spec spec in ruinSpecs)
            {
                bool done = false;
                while (cursor < candidates.Count && !done)
                {
                    Vector2 c = candidates[cursor++];
                    if (TryGround(c.x, c.y, area.max.y + 20f, ctx, out Vector3 point, out string why))
                    {
                        Create(ruinsGroup, spec, point, rng, ctx);
                        done = true;
                    }
                }
                if (!done) { ctx.failed++; ctx.log.AppendLine("FAILED (no free ground left): " + spec.name); }
            }

            // 2) Small Ruined District supplies (restored at their old XZ, nudged if blocked).
            foreach (Spec spec in District)
            {
                bool done = false;
                for (int ring = 0; ring <= 5 && !done; ring++)
                for (int dx = -ring; dx <= ring && !done; dx++)
                for (int dz = -ring; dz <= ring && !done; dz++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != ring) continue;
                    float x = spec.x + dx * 1.2f, z = spec.z + dz * 1.2f;
                    float top = TerrainHeight(x, z, 0f) + 2.2f; // below upper floors / roofs
                    if (TryGround(x, z, top, ctx, out Vector3 point, out string why, 1.8f))
                    {
                        Create(districtGroup, spec, point, rng, ctx);
                        done = true;
                    }
                }
                if (!done) { ctx.failed++; ctx.log.AppendLine("FAILED (blocked): " + spec.name); }
            }

            Physics.SyncTransforms();
            string verify = Verify(root);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene.");

            var report = new StringBuilder();
            report.AppendLine(DateTime.Now.ToString("s") + " place");
            report.AppendLine("Backup: " + backup);
            report.AppendLine("Placed " + ctx.placed + ", failed " + ctx.failed
                + ", removed from main settlement " + ctx.settlementRemoved);
            report.Append(Totals(ruinsGroup, "03 Ruins"));
            report.Append(Totals(districtGroup, "06 Small Ruined District"));
            report.AppendLine();
            report.Append(verify);
            report.AppendLine();
            report.Append(ctx.log);
            report.AppendLine();
            report.Append(Diagnose());
            File.WriteAllText(ReportFolder + "/report.txt", report.ToString());
        }

        private static Transform NewGroup(Transform root, string name)
        {
            var group = new GameObject(name).transform;
            group.SetParent(root, false);
            return group;
        }

        private static Bounds AreaBounds(Transform area)
        {
            Renderer[] renderers = area.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(area.position, new Vector3(40f, 4f, 40f));
            Bounds b = renderers[0].bounds;
            foreach (Renderer r in renderers) b.Encapsulate(r.bounds);
            return b;
        }

        private static List<Vector2> Candidates(Bounds area, System.Random rng)
        {
            var list = new List<Vector2>();
            float step = 2.6f;
            for (float x = area.min.x - AreaPadding; x <= area.max.x + AreaPadding; x += step)
            for (float z = area.min.z - AreaPadding; z <= area.max.z + AreaPadding; z += step)
                list.Add(new Vector2(x + (float)(rng.NextDouble() - .5) * 1.6f,
                    z + (float)(rng.NextDouble() - .5) * 1.6f));
            // Shuffle, then a greedy pass keeps the spread even.
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
            return list;
        }

        private static float TerrainHeight(float x, float z, float fallback)
        {
            foreach (Terrain terrain in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                Vector3 local = new Vector3(x, 0f, z) - terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                if (local.x >= 0f && local.z >= 0f && local.x <= size.x && local.z <= size.z)
                    return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            }
            return fallback;
        }

        // Finds walkable ground (terrain or a floor slab near terrain height) with room above it.
        private static bool TryGround(float x, float z, float fromY, Context ctx, out Vector3 point, out string why,
            float maxAboveTerrain = 1.2f)
        {
            point = default;
            why = null;
            if (ctx.settlement != null)
            {
                Vector2 d = new Vector2(x - ctx.settlement.position.x, z - ctx.settlement.position.z);
                if (d.sqrMagnitude < SettlementClearRadius * SettlementClearRadius) { why = "settlement"; return false; }
            }
            foreach (Vector3 other in ctx.reserved)
                if ((new Vector2(other.x - x, other.z - z)).sqrMagnitude < MinSpacing * MinSpacing)
                { why = "spacing"; return false; }

            float terrain = TerrainHeight(x, z, float.NaN);
            Vector3 origin = new Vector3(x, Mathf.Max(fromY, float.IsNaN(terrain) ? fromY : terrain + 1f), z);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 400f, ~0, QueryTriggerInteraction.Ignore);
            if (hits.Length == 0) { why = "no ground"; return false; }
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            RaycastHit hit = default;
            bool found = false;
            foreach (RaycastHit h in hits)
            {
                if (h.collider.GetComponentInParent<InventoryPickup>() != null) continue;
                if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue; // loose props
                hit = h; found = true; break;
            }
            if (!found) { why = "only props"; return false; }
            if (hit.normal.y < .8f) { why = "steep"; return false; }
            if (!float.IsNaN(terrain) && hit.point.y - terrain > maxAboveTerrain) { why = "on top of something"; return false; }
            if (!float.IsNaN(terrain) && terrain - hit.point.y > 1.5f) { why = "under terrain"; return false; }

            Vector3 p = hit.point;
            Collider[] blockers = Physics.OverlapBox(p + Vector3.up * .8f, new Vector3(.6f, .65f, .6f),
                Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            foreach (Collider c in blockers)
                if (c.GetComponentInParent<InventoryPickup>() == null) { why = "blocked by " + c.name; return false; }
            // A player must be able to stand next to it (no wall hugging).
            Collider[] around = Physics.OverlapCapsule(p + Vector3.up * .6f, p + Vector3.up * 1.6f, .9f, ~0,
                QueryTriggerInteraction.Ignore);
            foreach (Collider c in around)
                if (c != hit.collider && !(c is TerrainCollider) && c.GetComponentInParent<InventoryPickup>() == null)
                { why = "too close to " + c.name; return false; }

            point = p;
            return true;
        }

        private static void Create(Transform group, Spec spec, Vector3 ground, System.Random rng, Context ctx)
        {
            if (!ctx.prefabs.TryGetValue(spec.prefab, out GameObject prefab))
            {
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabRoot + spec.prefab + ".prefab");
                if (prefab == null) throw new InvalidOperationException("Missing survival prefab: " + spec.prefab);
                ctx.prefabs[spec.prefab] = prefab;
            }
            var pickup = new GameObject(spec.name);
            pickup.transform.SetParent(group, false);
            pickup.transform.SetPositionAndRotation(ground, Quaternion.identity);
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(prefab, pickup.transform);
            visual.name = "Item Visual";
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = ctx.material;
                renderer.sharedMaterials = materials;
            }
            InventoryPickup component = pickup.AddComponent<InventoryPickup>();
            component.Configure(spec.item, spec.quantity, spec.item == PrototypeInventory.ItemType.Scrap
                || spec.item == PrototypeInventory.ItemType.Wood ? LootSeconds : 0f);
            component.ConfigureRespawn(spec.respawn);
            PickupPhysics.Ensure(pickup);
            pickup.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);

            // Sit the collider's bottom on the ground so it neither floats nor sinks.
            BoxCollider box = pickup.GetComponent<BoxCollider>();
            float bottom = pickup.transform.TransformPoint(box.center - Vector3.up * box.size.y * .5f).y;
            pickup.transform.position += Vector3.up * (ground.y + .02f - bottom);
            EditorUtility.SetDirty(component);
            ctx.reserved.Add(ground);
            ctx.placed++;
            ctx.log.AppendLine(spec.name + " (" + spec.item + " x" + spec.quantity + ", respawn " + spec.respawn + "s) at "
                + ground.ToString("F1") + " on " + GroundName(ground));
        }

        private static string GroundName(Vector3 p)
        {
            return Physics.Raycast(p + Vector3.up * .3f, Vector3.down, out RaycastHit hit, 1f, ~0,
                QueryTriggerInteraction.Ignore) ? hit.collider.name : "?";
        }

        private static string Totals(Transform group, string label)
        {
            var pickups = group.GetComponentsInChildren<InventoryPickup>(true);
            int scrapPickups = pickups.Count(p => p.Item == PrototypeInventory.ItemType.Scrap);
            int woodPickups = pickups.Count(p => p.Item == PrototypeInventory.ItemType.Wood);
            int scrap = pickups.Where(p => p.Item == PrototypeInventory.ItemType.Scrap).Sum(p => p.Quantity);
            int wood = pickups.Where(p => p.Item == PrototypeInventory.ItemType.Wood).Sum(p => p.Quantity);
            return label + ": " + pickups.Length + " pickups, scrap " + scrapPickups + " (" + scrap + " total), wood "
                + woodPickups + " (" + wood + " total), other " + (pickups.Length - scrapPickups - woodPickups) + "\n";
        }

        // Each pickup's collider bottom against the ground straight below it.
        private static string Verify(Transform root)
        {
            var sb = new StringBuilder("Ground check (collider bottom - ground):\n");
            int bad = 0;
            foreach (InventoryPickup p in root.GetComponentsInChildren<InventoryPickup>(true))
            {
                BoxCollider box = p.GetComponent<BoxCollider>();
                if (box == null) continue;
                Vector3 bottom = p.transform.TransformPoint(box.center - Vector3.up * box.size.y * .5f);
                bool wasEnabled = box.enabled;
                box.enabled = false;
                bool hitGround = Physics.Raycast(bottom + Vector3.up * .5f, Vector3.down, out RaycastHit hit, 5f, ~0,
                    QueryTriggerInteraction.Ignore);
                box.enabled = wasEnabled;
                float gap = hitGround ? bottom.y - hit.point.y : float.NaN;
                bool ok = hitGround && Mathf.Abs(gap) < .1f && p.gameObject.activeInHierarchy;
                if (!ok) bad++;
                if (!ok || p.transform.parent.name == RuinsGroup)
                    sb.AppendLine((ok ? "  ok  " : "  BAD ") + p.name + " gap " + gap.ToString("F2") + " active "
                        + p.gameObject.activeInHierarchy);
            }
            sb.AppendLine("Bad: " + bad);
            return sb.ToString();
        }

        // Which scene backups still contained InventoryPickup components.
        private static string Diagnose()
        {
            var sb = new StringBuilder("Diagnosis: InventoryPickup count per scene file (oldest first)\n");
            var files = new List<string> { ScenePath };
            if (Directory.Exists("Backups"))
                files.AddRange(Directory.GetFiles("Backups", "ExplorationBlockout*.unity", SearchOption.AllDirectories));
            foreach (string f in files.Distinct().OrderBy(f => File.GetLastWriteTime(f)))
            {
                try
                {
                    string text = File.ReadAllText(f);
                    int count = 0, i = 0;
                    while ((i = text.IndexOf(PickupGuid, i, StringComparison.Ordinal)) >= 0) { count++; i++; }
                    bool root = text.Contains("m_Name: " + RootName + "\n");
                    sb.AppendLine(File.GetLastWriteTime(f).ToString("MM-dd HH:mm:ss") + "  pickups " + count.ToString().PadLeft(3)
                        + "  root " + (root ? "yes" : "no ") + "  " + f);
                }
                catch (Exception e) { sb.AppendLine(f + " unreadable: " + e.Message); }
            }
            return sb.ToString();
        }
    }
}
