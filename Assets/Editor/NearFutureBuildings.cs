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
    // Near-future restyle of the roadside cabins, ruined near-future copies of the same cabins,
    // and a small Fallout-style town street inside the Exploration Area.
    // Everything is additive: new materials in Assets/Environment/NearFutureBuildings, new scene roots,
    // and a "Near-Future Kit" child on each cabin. Every step has a matching revert/remove menu item.
    public static partial class RoadsideBuildings
    {
        private const string NfRequest = "Temp/NearFutureBuildings.job";
        private const string NfFolder = "Assets/Environment/NearFutureBuildings";
        private const string NfReportFolder = "Tools/NearFutureBuildings";
        private const string NfKitName = "Near-Future Kit";
        private const string NfTownRoot = "10 Exploration Town (Near-Future)";
        private const string NfRuinsRoot = "11 Ruined Near-Future Houses";
        private const float NfCabinScale = 2.15f;
        private static string nfBackup;
        private static readonly string[] NfKnownCommands = {
            "all", "style", "town", "ruins", "revert-style", "remove-town", "remove-ruins", "view-town", "view-ruins", "mute", "board-doors", "match-terrain", "revert-terrain", "ground-buildings", "scale-vehicles", "fix-kits"
        };

        private sealed class NfMaterials
        {
            public Material panel, roof, metal, darkMetal, glass, windowDark, windowLit, shopGlow, solar;
            public Material neonCyan, neonAmber, neonMagenta, neonRed, neonDead;
            public Material ruinedPanel, ruinedRoof, soot, hole, concrete, debris, charred, rust;
            public Material[] facades, ruinedFacades, awnings;
        }

        [InitializeOnLoadMethod]
        private static void NfInitialize() { EditorApplication.update += NfProcessRequest; }

        private static void NfProcessRequest()
        {
            if (!File.Exists(NfRequest) || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode) return;
            string[] commands;
            try
            {
                // One command per line. Leave the file for a newer build if any command is unknown here.
                commands = File.ReadAllLines(NfRequest).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                if (commands.Any(c => Array.IndexOf(NfKnownCommands, c.Split(' ')[0]) < 0)) return;
                File.Delete(NfRequest);
            }
            catch (IOException) { return; }
            Directory.CreateDirectory(NfReportFolder);
            foreach (string command in commands)
            {
                try
                {
                    File.WriteAllText(NfReportFolder + "/last-command.txt", command + " started " + DateTime.Now.ToString("s"));
                    NfRun(command);
                    File.AppendAllText(NfReportFolder + "/last-command.txt", "\nfinished " + DateTime.Now.ToString("s"));
                }
                catch (Exception e)
                {
                    File.WriteAllText(NfReportFolder + "/error.txt", DateTime.Now.ToString("s") + " " + command + "\n" + e);
                    Debug.LogException(e);
                }
            }
        }

        private static void NfRun(string command)
        {
            if (command == "all") NfApplyAll();
            else if (command == "style") ApplyNearFutureStyle();
            else if (command == "town") BuildExplorationTown();
            else if (command == "ruins") AddRuinedNearFutureHouses();
            else if (command == "revert-style") RevertNearFutureStyle();
            else if (command == "remove-town") RemoveExplorationTown();
            else if (command == "remove-ruins") RemoveRuinedNearFutureHouses();
            else if (command == "view-town") NfFrame(NfTownRoot);
            else if (command == "view-ruins") NfFrame(NfRuinsRoot);
            else if (command.StartsWith("mute")) MuteNearFutureColors(command);
            else if (command == "board-doors") BoardUpTownDoors();
            else if (command.StartsWith("match-terrain")) MatchTerrainToBuildings(command);
            else if (command == "revert-terrain") RevertTerrainLayers();
            else if (command == "ground-buildings") GroundFloatingBuildings();
            else if (command == "scale-vehicles") ScaleAbandonedVehiclesToHound();
            else if (command == "fix-kits") FixFloatingKitParts();
        }

        // ------------------------------------------------------------------ menu

        [MenuItem("Alpha Project/Environment/Near-Future/Apply All (Style + Town + Ruins)")]
        public static void NfApplyAll()
        {
            ApplyNearFutureStyle();
            BuildExplorationTown();
            AddRuinedNearFutureHouses();
            NfFrame(NfTownRoot);
        }

        [MenuItem("Alpha Project/Environment/Near-Future/1 Restyle Roadside Houses")]
        public static void ApplyNearFutureStyle()
        {
            Scene scene = NfRequireScene();
            GameObject root = GameObject.Find(RootName);
            if (root == null) throw new InvalidOperationException(RootName + " is missing.");
            NfBackupScene(scene);
            NfMaterials m = NfLoadMaterials();
            var report = new StringBuilder("Near-future house restyle\nBackup: " + nfBackup + "\n");
            int styled = 0, skipped = 0;
            foreach (Transform house in NfHouses(root))
            {
                if (house.Find(NfKitName) != null) { skipped++; continue; }
                NfSetHouseMaterials(house, m.panel, m.roof, true);
                Random rng = new Random(house.name.GetHashCode() & 0x7fffffff);
                Transform kit = NfBuildHouseKit(house, m, rng);
                Undo.RegisterCreatedObjectUndo(kit.gameObject, "Near-future house kit");
                styled++;
                report.AppendLine("STYLED " + house.name + " at " + house.position);
            }
            report.AppendLine("TOTAL styled=" + styled + " alreadyStyled=" + skipped);
            NfSave(scene, "style.txt", report);
            Debug.Log("Near-future style applied to " + styled + " houses (" + skipped + " already styled).");
        }

        [MenuItem("Alpha Project/Environment/Near-Future/2 Build Exploration Town Street")]
        public static void BuildExplorationTown()
        {
            Scene scene = NfRequireScene();
            if (GameObject.Find(NfTownRoot) != null) { Debug.Log("Exploration town already exists; remove it first to rebuild."); return; }
            NfBackupScene(scene);
            NfMaterials m = NfLoadMaterials();
            NfContext ctx = NfBuildContext(scene);
            Bounds area = NfExplorationArea(ctx);
            var report = new StringBuilder("Exploration Area near-future town\nBackup: " + nfBackup + "\nArea: " + area + "\n");
            var root = new GameObject(NfTownRoot);
            var rng = new Random(20261128);
            int built = 0, ruined = 0;
            var rejected = new Dictionary<string, int>();
            try
            {
                for (int s = 0; s < ctx.container.Splines.Count && built < 30; s++)
                {
                    float width = ctx.widths.Length > s ? ctx.widths[s] : 9f;
                    var points = NfSamplePolyline(ctx.container, s, 3f);
                    foreach (float side in new[] { -1f, 1f })
                    {
                        float nextFree = 0f, travelled = 0f;
                        for (int i = 1; i < points.Count && built < 30; i++)
                        {
                            travelled += Vector2.Distance(points[i - 1], points[i]);
                            if (travelled < nextFree) continue;
                            Vector2 p = points[i];
                            if (!ContainsXZ(NfShrink(area, 10f), p)) continue;
                            Vector2 tangent = (points[i] - points[i - 1]).normalized;
                            if (tangent.sqrMagnitude < .5f) continue;
                            Vector2 lateral = new Vector2(-tangent.y, tangent.x) * side;
                            float w = 10f + (float)rng.NextDouble() * 6f;
                            float d = 9f + (float)rng.NextDouble() * 4f;
                            int floors = rng.NextDouble() < .45 ? 3 : 2;
                            bool isRuin = rng.NextDouble() < .5;
                            Vector2 centre = p + lateral * (width * .5f + 3.5f + d * .5f);
                            Vector2 forward = -lateral;
                            string issue = NfTownSiteIssue(ctx, area, centre, forward, w, d, out float baseY, out float slope, out Bounds aabb);
                            if (issue != null)
                            {
                                rejected[issue] = rejected.TryGetValue(issue, out int n) ? n + 1 : 1;
                                continue;
                            }
                            var lot = new GameObject((isRuin ? "Ruined " : "") + "Town Building " + (built + 1).ToString("D2"));
                            lot.transform.SetParent(root.transform, false);
                            NfTownBuilding(lot.transform, m, rng, w, d, floors, isRuin, slope);
                            lot.transform.position = new Vector3(centre.x, baseY, centre.y);
                            lot.transform.rotation = Quaternion.LookRotation(new Vector3(forward.x, 0, forward.y), Vector3.up);
                            ctx.occupied.Add(aabb);
                            built++;
                            if (isRuin) ruined++;
                            nextFree = travelled + w + 4f + (float)rng.NextDouble() * 5f;
                            report.AppendLine("BUILD " + lot.name + " spline=" + s + " centre=" + centre + " size=" + w.ToString("F1") + "x" + d.ToString("F1") +
                                " floors=" + floors + " ground=" + baseY.ToString("F2") + " slope=" + slope.ToString("F2"));
                        }
                    }
                }
                foreach (var pair in rejected) report.AppendLine("REJECTED " + pair.Key + ": " + pair.Value);
                report.AppendLine("TOTAL " + built + " town buildings (" + ruined + " ruined, " + (built - ruined) + " intact)");
                if (built == 0) throw new InvalidOperationException("No valid town sites found in the Exploration Area.");
                Undo.RegisterCreatedObjectUndo(root, "Build exploration town");
                NfSave(scene, "town.txt", report);
                Debug.Log("Built " + built + " near-future town buildings. " + NfReportFolder + "/town.txt");
            }
            catch (Exception e)
            {
                Object.DestroyImmediate(root);
                Directory.CreateDirectory(NfReportFolder);
                File.WriteAllText(NfReportFolder + "/town-failed.txt", report + "\n" + e);
                throw;
            }
        }

        [MenuItem("Alpha Project/Environment/Near-Future/3 Add Ruined Near-Future Houses")]
        public static void AddRuinedNearFutureHouses()
        {
            Scene scene = NfRequireScene();
            if (GameObject.Find(NfRuinsRoot) != null) { Debug.Log("Ruined near-future houses already exist; remove them first to rebuild."); return; }
            var prefabs = BuildingPaths.Select(p => AssetDatabase.LoadAssetAtPath<GameObject>(p)).ToArray();
            if (prefabs.Any(p => p == null)) throw new InvalidOperationException("A cabin prefab is missing.");
            NfBackupScene(scene);
            NfMaterials m = NfLoadMaterials();
            NfContext ctx = NfBuildContext(scene);
            var report = new StringBuilder("Ruined near-future houses (same cabins, collapsed)\nBackup: " + nfBackup + "\n");
            var root = new GameObject(NfRuinsRoot);
            var groups = new Dictionary<string, Transform>();
            var counts = new Dictionary<string, int>();
            var rejected = new Dictionary<string, int>();
            var rng = new Random(4242);
            int added = 0;
            try
            {
                foreach (Candidate site in RuinCandidates())
                {
                    if (added >= 12) break;
                    if (counts.TryGetValue(site.district, out int count) && count >= 3) continue;
                    Vector2 point = site.point;
                    if (site.usesRoad)
                    {
                        if (site.spline >= ctx.container.Splines.Count) continue;
                        var spline = ctx.container.Splines[site.spline];
                        Vector3 c = ctx.container.transform.TransformPoint((Vector3)spline.EvaluatePosition(site.t));
                        Vector3 a = ctx.container.transform.TransformPoint((Vector3)spline.EvaluatePosition(Mathf.Max(0, site.t - .002f)));
                        Vector3 b = ctx.container.transform.TransformPoint((Vector3)spline.EvaluatePosition(Mathf.Min(1, site.t + .002f)));
                        Vector2 tangent = new Vector2(b.x - a.x, b.z - a.z).normalized;
                        // A little closer to the road than the old ruins so these sites are new.
                        point = new Vector2(c.x, c.z) + new Vector2(-tangent.y, tangent.x) * site.side * (site.offset - 10f);
                    }
                    RoadSegment near = NearestRoad(point, ctx.roads);
                    Vector2 forward = (Closest(point, near.a, near.b) - point).normalized;
                    int variant = added % prefabs.Length;

                    var wrapper = new GameObject("Ruined NF House " + (added + 1).ToString("D2") + " (" + prefabs[variant].name + ")");
                    var cabin = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[variant], scene);
                    PrefabUtility.UnpackPrefabInstance(cabin, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    cabin.name = prefabs[variant].name + " (collapsed)";
                    cabin.transform.SetParent(wrapper.transform, false);
                    cabin.transform.localPosition = Vector3.zero;
                    cabin.transform.localRotation = Quaternion.identity;
                    cabin.transform.localScale = Vector3.one * (variant == 2 ? 2f : NfCabinScale);
                    Bounds raw = CombinedBounds(cabin);
                    cabin.transform.position -= new Vector3(raw.center.x, raw.min.y, raw.center.z);
                    NfSetHouseMaterials(cabin.transform, m.ruinedPanel, m.ruinedRoof, false);
                    Transform kit = NfBuildHouseKit(cabin.transform, m, rng);
                    NfCollapseHouse(cabin.transform, kit, m, rng);

                    wrapper.transform.rotation = Quaternion.LookRotation(new Vector3(forward.x, 0, forward.y), Vector3.up) *
                                                 Quaternion.Euler(0, (float)rng.NextDouble() * 30f - 15f, 0);
                    wrapper.transform.position = new Vector3(point.x, 0, point.y);
                    Bounds footprint = CombinedBounds(wrapper);
                    string reason;
                    float top = 0, clearance = 0;
                    try { reason = RuinSiteIssue(footprint, ctx.roads, ctx.occupied, ctx.trees, ctx.areas, out top, out clearance); }
                    catch (InvalidOperationException) { reason = "outside terrain"; }
                    if (reason != null)
                    {
                        rejected[reason] = rejected.TryGetValue(reason, out int n) ? n + 1 : 1;
                        Object.DestroyImmediate(wrapper);
                        continue;
                    }
                    if (!groups.TryGetValue(site.district, out Transform group))
                    {
                        group = new GameObject(site.district).transform;
                        group.SetParent(root.transform, false);
                        groups.Add(site.district, group);
                    }
                    wrapper.transform.SetParent(group, true);
                    wrapper.transform.position += Vector3.up * (top - footprint.min.y - .06f);
                    footprint = CombinedBounds(wrapper);
                    ctx.occupied.Add(footprint);
                    counts[site.district] = count + 1;
                    added++;
                    report.AppendLine("PLACE " + wrapper.name + " | " + site.district + " | " + footprint.center +
                                      " | size=" + footprint.size + " | road clearance=" + clearance.ToString("F1") + "m");
                }
                foreach (var pair in counts) report.AppendLine("DISTRICT " + pair.Key + ": " + pair.Value);
                foreach (var pair in rejected) report.AppendLine("REJECTED " + pair.Key + ": " + pair.Value);
                report.AppendLine("TOTAL " + added + " ruined near-future houses");
                if (added == 0) throw new InvalidOperationException("No valid ruin sites found.");
                Undo.RegisterCreatedObjectUndo(root, "Add ruined near-future houses");
                NfSave(scene, "ruins.txt", report);
                Debug.Log("Added " + added + " ruined near-future houses. " + NfReportFolder + "/ruins.txt");
            }
            catch (Exception e)
            {
                Object.DestroyImmediate(root);
                Directory.CreateDirectory(NfReportFolder);
                File.WriteAllText(NfReportFolder + "/ruins-failed.txt", report + "\n" + e);
                throw;
            }
        }

        // Lowers saturation of every NF material and dims the emissive ones. Runs on the material assets,
        // so the whole town, the houses and the ruins change at once. "mute 0.5 0.4" = keep 50% saturation, 40% glow.
        [MenuItem("Alpha Project/Environment/Near-Future/Mute Colors (less saturation and glow)")]
        public static void NfMuteMenu() { MuteNearFutureColors("mute"); }

        public static void MuteNearFutureColors(string command)
        {
            string[] args = command.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            float keepSaturation = args.Length > 1 ? float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : .5f;
            float keepGlow = args.Length > 2 ? float.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : .4f;
            var report = new StringBuilder("Muted NF materials: saturation x" + keepSaturation + ", glow x" + keepGlow + "\n");
            int count = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { NfFolder + "/Materials" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null) continue;
                Undo.RecordObject(material, "Mute near-future colors");
                if (material.HasProperty("_BaseColor"))
                {
                    Color before = material.GetColor("_BaseColor");
                    Color.RGBToHSV(before, out float h, out float sat, out float v);
                    Color after = Color.HSVToRGB(h, sat * keepSaturation, v);
                    after.a = before.a;
                    material.SetColor("_BaseColor", after);
                    report.AppendLine(material.name + " base " + before + " -> " + after);
                }
                if (material.IsKeywordEnabled("_EMISSION") && material.HasProperty("_EmissionColor"))
                {
                    Color before = material.GetColor("_EmissionColor");
                    float intensity = Mathf.Max(before.r, Mathf.Max(before.g, before.b));
                    if (intensity > 0f)
                    {
                        Color.RGBToHSV(before / intensity, out float h, out float sat, out float v);
                        Color after = Color.HSVToRGB(h, sat * Mathf.Lerp(keepSaturation, 1f, .3f), v) * (intensity * keepGlow);
                        material.SetColor("_EmissionColor", after);
                        report.AppendLine(material.name + " glow " + before + " -> " + after);
                    }
                }
                EditorUtility.SetDirty(material);
                count++;
            }
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory(NfReportFolder);
            File.WriteAllText(NfReportFolder + "/mute-" + DateTime.Now.ToString("HHmmss") + ".txt", report + "TOTAL " + count + " materials\n");
            Debug.Log("Muted " + count + " near-future materials.");
        }

        // Replaces the flat black doors and smashed shop windows of the town with deliberately barricaded openings:
        // ruins get nailed planks, cross braces and scrap sheet patches; intact shops get a bolted steel plate with bars.
        [MenuItem("Alpha Project/Environment/Near-Future/Barricade Town Doors")]
        public static void BoardUpTownDoors()
        {
            Scene scene = NfRequireScene();
            GameObject root = GameObject.Find(NfTownRoot);
            if (root == null) throw new InvalidOperationException(NfTownRoot + " is missing.");
            NfBackupScene(scene);
            NfMaterials m = NfLoadMaterials();
            Material wood = NfMat("NF Boarded Wood", new Color(.46f, .41f, .35f), 0f, .12f);
            Material woodDark = NfMat("NF Boarded Wood Dark", new Color(.33f, .29f, .25f), 0f, .08f);
            Material steel = NfMat("NF Reinforced Steel", new Color(.43f, .44f, .45f), .7f, .3f);
            Material scrap = NfMat("NF Scrap Sheet", new Color(.45f, .36f, .3f), .55f, .2f);
            var targets = root.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name == "Door" || t.name == "Doorway" || t.name == "Smashed Shop Window").ToArray();
            int boarded = 0, plated = 0;
            foreach (Transform opening in targets)
            {
                Transform parent = opening.parent;
                if (parent.Find(opening.name + " Barricade") != null) continue;
                Vector3 c = opening.localPosition, s = opening.localScale;
                float front = c.z + s.z * .5f;
                var rng = new Random(Mathf.Abs((opening.position.x * 73.1f + opening.position.z * 19.7f).GetHashCode()));
                Transform g = NfGroup(parent, opening.name + " Barricade");
                Undo.RecordObject(opening.GetComponent<Renderer>(), "Barricade doors");
                if (opening.name == "Door")
                {
                    opening.GetComponent<Renderer>().sharedMaterial = m.darkMetal;
                    NfBox(g, "Steel Plate", new Vector3(c.x, c.y, front + .03f), new Vector3(s.x + .12f, s.y + .06f, .05f), steel);
                    foreach (float fy in new[] { -.32f, 0f, .32f })
                    {
                        float y = c.y + fy * s.y;
                        NfBox(g, "Cross Bar", new Vector3(c.x, y, front + .09f), new Vector3(s.x + .4f, .12f, .07f), m.darkMetal);
                        foreach (float fx in new[] { -.5f, .5f })
                            NfBox(g, "Bolt", new Vector3(c.x + fx * (s.x + .3f), y, front + .13f), new Vector3(.06f, .06f, .03f), m.metal, shadows: false);
                    }
                    NfBox(g, "Hinge Post", new Vector3(c.x - s.x * .5f - .08f, c.y, front + .06f), new Vector3(.1f, s.y + .1f, .1f), m.darkMetal);
                    NfBox(g, "Lock Box", new Vector3(c.x + s.x * .3f, c.y, front + .14f), new Vector3(.18f, .26f, .08f), steel);
                    plated++;
                    continue;
                }
                opening.GetComponent<Renderer>().sharedMaterial = woodDark;
                float w = s.x, h = s.y;
                NfBox(g, "Post Left", new Vector3(c.x - w * .5f + .06f, c.y, front + .03f), new Vector3(.12f, h + .15f, .08f), woodDark);
                NfBox(g, "Post Right", new Vector3(c.x + w * .5f - .06f, c.y, front + .03f), new Vector3(.12f, h + .15f, .08f), woodDark);
                int planks = Mathf.Max(3, Mathf.FloorToInt(h / .3f));
                for (int i = 0; i < planks; i++)
                {
                    if (rng.NextDouble() < .15) continue; // a gap between boards
                    float y = c.y - h * .5f + h * (i + .5f) / planks;
                    float len = w + NfRange(rng, .05f, .35f);
                    NfBox(g, "Plank", new Vector3(c.x + NfRange(rng, -.1f, .1f), y, front + .07f + (i % 2) * .012f),
                        new Vector3(len, NfRange(rng, .18f, .24f), .035f), i % 3 == 0 ? woodDark : wood, false,
                        Quaternion.Euler(0, 0, NfRange(rng, -5f, 5f)));
                }
                float diagonal = Mathf.Atan2(h, w) * Mathf.Rad2Deg;
                float span = Mathf.Sqrt(w * w + h * h) * .92f;
                NfBox(g, "Brace", new Vector3(c.x, c.y, front + .11f), new Vector3(span, .2f, .04f), wood, false, Quaternion.Euler(0, 0, diagonal));
                if (w > 2f || rng.NextDouble() < .5)
                    NfBox(g, "Brace", new Vector3(c.x, c.y, front + .125f), new Vector3(span, .2f, .04f), woodDark, false, Quaternion.Euler(0, 0, -diagonal));
                int sheets = w > 3f ? 2 : rng.NextDouble() < .6 ? 1 : 0;
                for (int i = 0; i < sheets; i++)
                    NfBox(g, "Scrap Sheet", new Vector3(c.x + NfRange(rng, -w * .3f, w * .3f), c.y + NfRange(rng, -h * .25f, h * .2f), front + .095f),
                        new Vector3(Mathf.Min(w * .45f, 1.6f), h * NfRange(rng, .3f, .45f), .02f), i == 0 ? scrap : m.rust, false,
                        Quaternion.Euler(0, 0, NfRange(rng, -8f, 8f)));
                boarded++;
            }
            NfSave(scene, "barricade-doors.txt", new StringBuilder("Barricaded openings: boarded=" + boarded + " steel-plated doors=" + plated +
                "\nBackup: " + nfBackup + "\n"));
            Debug.Log("Barricaded " + boarded + " openings and plated " + plated + " doors.");
        }

        // Gives the terrain the same muted look as the buildings: every terrain layer gets a desaturated,
        // slightly grey-warm copy of its colour texture and a new TerrainLayer asset that points at it.
        // The original layers are not changed; their paths are saved so "Revert Terrain Colors" can swap them back.
        private const string NfTerrainFolder = NfFolder + "/TerrainMatched";
        private const string NfTerrainRecord = NfReportFolder + "/terrain-layers-original.txt";

        [MenuItem("Alpha Project/Environment/Near-Future/Match Terrain Colors To Buildings")]
        public static void NfMatchTerrainMenu() { MatchTerrainToBuildings("match-terrain"); }

        public static void MatchTerrainToBuildings(string command)
        {
            Scene scene = NfRequireScene();
            string[] args = command.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            float keepSaturation = args.Length > 1 ? float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : .5f;
            float greyMix = args.Length > 2 ? float.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : .12f;
            Terrain[] terrains = Terrain.activeTerrains;
            if (terrains.Length == 0) throw new InvalidOperationException("No active terrains.");
            if (File.Exists(NfTerrainRecord))
                throw new InvalidOperationException("Terrain already matched. Use Revert Terrain Colors first, then run again.");
            NfBackupScene(scene);
            NfEnsureFolder(NfTerrainFolder);
            string backupFolder = Path.GetDirectoryName(nfBackup) + "/TerrainData";
            Directory.CreateDirectory(backupFolder);
            var record = new StringBuilder();
            var report = new StringBuilder("Terrain matched to buildings: saturation x" + keepSaturation + ", grey mix " + greyMix + "\n");
            var map = new Dictionary<TerrainLayer, TerrainLayer>();
            var done = new HashSet<TerrainData>();
            foreach (Terrain terrain in terrains)
            {
                TerrainData data = terrain.terrainData;
                if (data == null || !done.Add(data)) continue;
                string dataPath = AssetDatabase.GetAssetPath(data);
                if (!string.IsNullOrEmpty(dataPath) && File.Exists(dataPath))
                    File.Copy(dataPath, backupFolder + "/" + Path.GetFileName(dataPath), true);
                TerrainLayer[] layers = data.terrainLayers;
                record.AppendLine(dataPath + "|" + string.Join(";", layers.Select(l => l == null ? "" : AssetDatabase.GetAssetPath(l))));
                var replaced = new TerrainLayer[layers.Length];
                for (int i = 0; i < layers.Length; i++)
                {
                    TerrainLayer source = layers[i];
                    if (source == null) { replaced[i] = null; continue; }
                    if (!map.TryGetValue(source, out TerrainLayer copy))
                    {
                        copy = NfMutedLayer(source, keepSaturation, greyMix, report);
                        map.Add(source, copy);
                    }
                    replaced[i] = copy;
                }
                Undo.RecordObject(data, "Match terrain colours");
                data.terrainLayers = replaced;
                EditorUtility.SetDirty(data);
                report.AppendLine("TERRAIN " + terrain.name + " (" + dataPath + ") layers=" + layers.Length);
            }
            Directory.CreateDirectory(NfReportFolder);
            File.WriteAllText(NfTerrainRecord, record.ToString());
            report.AppendLine("TerrainData backup: " + backupFolder);
            NfSave(scene, "terrain-match.txt", report);
            Debug.Log("Matched " + map.Count + " terrain layers on " + done.Count + " terrains to the building palette.");
        }

        private static TerrainLayer NfMutedLayer(TerrainLayer source, float keepSaturation, float greyMix, StringBuilder report)
        {
            string name = "NF Muted " + source.name;
            string layerPath = NfTerrainFolder + "/" + name + ".terrainlayer";
            Texture2D muted = null;
            if (source.diffuseTexture != null)
            {
                Texture2D original = source.diffuseTexture;
                int w = Mathf.Min(original.width, 2048), h = Mathf.Min(original.height, 2048);
                RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                RenderTexture previous = RenderTexture.active;
                Graphics.Blit(original, rt);
                RenderTexture.active = rt;
                var readable = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                readable.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                readable.Apply();
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                Color32[] pixels = readable.GetPixels32();
                Color warmGrey = new Color(.52f, .5f, .46f);
                for (int i = 0; i < pixels.Length; i++)
                {
                    Color c = pixels[i];
                    Color.RGBToHSV(c, out float hue, out float sat, out float val);
                    Color d = Color.HSVToRGB(hue, sat * keepSaturation, val);
                    float luma = c.r * .299f + c.g * .587f + c.b * .114f;
                    d = Color.Lerp(d, warmGrey * (luma / .5f), greyMix);
                    d.a = c.a;
                    pixels[i] = d;
                }
                readable.SetPixels32(pixels);
                readable.Apply();
                string texturePath = NfTerrainFolder + "/" + name + ".png";
                File.WriteAllBytes(texturePath, readable.EncodeToPNG());
                Object.DestroyImmediate(readable);
                AssetDatabase.ImportAsset(texturePath, ImportAssetOptions.ForceUpdate);
                if (AssetImporter.GetAtPath(texturePath) is TextureImporter importer)
                {
                    importer.sRGBTexture = true;
                    importer.mipmapEnabled = true;
                    importer.wrapMode = TextureWrapMode.Repeat;
                    importer.maxTextureSize = 2048;
                    importer.SaveAndReimport();
                }
                muted = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
                report.AppendLine("LAYER " + source.name + " -> " + texturePath + " (" + w + "x" + h + ")");
            }
            var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(layerPath);
            bool create = layer == null;
            if (create) layer = new TerrainLayer();
            layer.diffuseTexture = muted != null ? muted : source.diffuseTexture;
            layer.normalMapTexture = source.normalMapTexture;
            layer.maskMapTexture = source.maskMapTexture;
            layer.tileSize = source.tileSize;
            layer.tileOffset = source.tileOffset;
            layer.normalScale = source.normalScale;
            layer.metallic = source.metallic;
            layer.smoothness = source.smoothness;
            layer.specular = source.specular;
            layer.diffuseRemapMin = source.diffuseRemapMin;
            layer.diffuseRemapMax = source.diffuseRemapMax;
            layer.maskMapRemapMin = source.maskMapRemapMin;
            layer.maskMapRemapMax = source.maskMapRemapMax;
            if (create) AssetDatabase.CreateAsset(layer, layerPath); else EditorUtility.SetDirty(layer);
            // Keep the original smoothness source (constant). The default reads smoothness from the colour
            // texture's alpha, which is fully opaque here and makes the ground mirror-glossy.
            var from = new SerializedObject(source).FindProperty("m_SmoothnessSource");
            var target = new SerializedObject(layer);
            var to = target.FindProperty("m_SmoothnessSource");
            if (from != null && to != null) { to.intValue = from.intValue; target.ApplyModifiedPropertiesWithoutUndo(); }
            return layer;
        }

        [MenuItem("Alpha Project/Environment/Near-Future/Revert Terrain Colors")]
        public static void RevertTerrainLayers()
        {
            Scene scene = NfRequireScene();
            if (!File.Exists(NfTerrainRecord)) { Debug.Log("No terrain colour change to revert."); return; }
            int count = 0;
            foreach (string line in File.ReadAllLines(NfTerrainRecord))
            {
                string[] parts = line.Split('|');
                if (parts.Length != 2) continue;
                var data = AssetDatabase.LoadAssetAtPath<TerrainData>(parts[0]);
                if (data == null) continue;
                TerrainLayer[] layers = parts[1].Split(';').Select(p => string.IsNullOrEmpty(p) ? null : AssetDatabase.LoadAssetAtPath<TerrainLayer>(p)).ToArray();
                Undo.RecordObject(data, "Revert terrain colours");
                data.terrainLayers = layers;
                EditorUtility.SetDirty(data);
                count++;
            }
            File.Move(NfTerrainRecord, NfTerrainRecord + "." + DateTime.Now.ToString("HHmmss") + ".reverted");
            NfSave(scene, "terrain-revert.txt", new StringBuilder("Restored original layers on " + count + " terrains\n"));
        }

        // Lowers every building whose base hovers above the ground. The ground is measured under the
        // structure's footprint (terrain height, or a flat collider such as a sidewalk or area pad) and the
        // building is dropped so its base sits a little below the lowest point, so no edge floats on a slope.
        // Loose debris of the collapsed houses is dropped onto the ground piece by piece.
        [MenuItem("Alpha Project/Environment/Near-Future/Snap Floating Buildings To Ground")]
        public static void GroundFloatingBuildings()
        {
            Scene scene = NfRequireScene();
            NfBackupScene(scene);
            Physics.SyncTransforms();
            var report = new StringBuilder("Snap floating buildings to ground\nBackup: " + nfBackup + "\n");
            int moved = 0, checkedCount = 0;

            GameObject houses = GameObject.Find(RootName);
            if (houses != null)
                foreach (Transform house in NfHouses(houses))
                {
                    checkedCount++;
                    if (NfDropToGround(house, house, NfCabinRenderers(house), .12f, report)) moved++;
                }
            GameObject ruins = GameObject.Find(NfRuinsRoot);
            if (ruins != null)
                foreach (Transform wrapper in ruins.transform.Cast<Transform>().SelectMany(g => g.Cast<Transform>()).ToArray())
                {
                    checkedCount++;
                    Transform cabin = wrapper.childCount > 0 ? wrapper.GetChild(0) : wrapper;
                    if (NfDropToGround(wrapper, wrapper, NfCabinRenderers(cabin), .12f, report)) moved++;
                    Transform kit = cabin.Find(NfKitName);
                    Transform rubble = kit != null ? kit.Find("Collapse Debris") : null;
                    if (rubble != null) NfSettleLoosePieces(rubble, wrapper);
                }
            GameObject town = GameObject.Find(NfTownRoot);
            if (town != null)
                foreach (Transform lot in town.transform.Cast<Transform>().ToArray())
                {
                    checkedCount++;
                    Transform structure = lot.Find("Structure");
                    var renderers = structure != null ? structure.GetComponentsInChildren<Renderer>().Where(r => r.name == "Foundation" || r.name == "Ground Floor").ToArray() : new Renderer[0];
                    if (renderers.Length == 0) continue;
                    if (NfDropToGround(lot, lot, renderers, .3f, report)) moved++;
                    Transform rubble = lot.Find("Details/Rubble");
                    if (rubble != null) NfSettleLoosePieces(rubble, lot);
                }
            GameObject oldRuins = GameObject.Find(RuinsRoot);
            if (oldRuins != null)
                foreach (Transform wrapper in oldRuins.transform.Cast<Transform>().SelectMany(g => g.Cast<Transform>()).ToArray())
                {
                    checkedCount++;
                    if (NfDropToGround(wrapper, wrapper, wrapper.GetComponentsInChildren<Renderer>(), .1f, report)) moved++;
                }
            report.AppendLine("TOTAL checked=" + checkedCount + " lowered=" + moved);
            NfSave(scene, "ground-buildings.txt", report);
            Debug.Log("Snapped " + moved + " of " + checkedCount + " buildings to the ground.");
        }

        // Ground height under a point, ignoring the given building. Uses the terrain and flat colliders
        // (roads, sidewalks, area pads) but not props like cars or other buildings.
        private static float NfGroundUnder(Vector3 point, Transform ignore)
        {
            float best = float.MinValue;
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                Vector3 o = terrain.transform.position, size = terrain.terrainData.size;
                if (point.x < o.x || point.x > o.x + size.x || point.z < o.z || point.z > o.z + size.z) continue;
                best = Mathf.Max(best, terrain.SampleHeight(point) + o.y);
            }
            foreach (RaycastHit hit in Physics.RaycastAll(new Vector3(point.x, point.y + 60f, point.z), Vector3.down, 200f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider is TerrainCollider || hit.collider.transform.IsChildOf(ignore)) continue;
                Bounds b = hit.collider.bounds;
                if (b.size.y > 1.2f || Mathf.Max(b.size.x, b.size.z) < 3f) continue; // not a flat ground piece
                best = Mathf.Max(best, hit.point.y);
            }
            return best;
        }

        private static bool NfDropToGround(Transform mover, Transform ignore, IEnumerable<Renderer> structure, float sink, StringBuilder report)
        {
            Renderer[] parts = structure.Where(r => r != null).ToArray();
            if (parts.Length == 0) return false;
            Bounds b = parts[0].bounds;
            foreach (Renderer r in parts.Skip(1)) b.Encapsulate(r.bounds);
            float lowest = float.MaxValue;
            foreach (float fx in new[] { -.42f, 0f, .42f })
            foreach (float fz in new[] { -.42f, 0f, .42f })
            {
                float g = NfGroundUnder(new Vector3(b.center.x + b.size.x * fx, b.max.y, b.center.z + b.size.z * fz), ignore);
                if (g > float.MinValue) lowest = Mathf.Min(lowest, g);
            }
            if (lowest == float.MaxValue) return false;
            float gap = b.min.y - lowest;
            if (gap <= .04f) return false; // already touching or slightly buried
            Undo.RecordObject(mover, "Snap building to ground");
            mover.position -= Vector3.up * (gap + sink);
            if (PrefabUtility.IsPartOfPrefabInstance(mover)) PrefabUtility.RecordPrefabInstancePropertyModifications(mover);
            report.AppendLine("LOWER " + mover.name + " by " + (gap + sink).ToString("F2") + "m at " + mover.position);
            return true;
        }

        private static void NfSettleLoosePieces(Transform rubble, Transform ignore)
        {
            Physics.SyncTransforms();
            foreach (Renderer piece in rubble.GetComponentsInChildren<Renderer>())
            {
                Bounds b = piece.bounds;
                float g = NfGroundUnder(new Vector3(b.center.x, b.max.y + 2f, b.center.z), ignore);
                if (g == float.MinValue) continue;
                float bury = piece.name.Contains("Soot") ? -.015f : b.size.y * .25f;
                Undo.RecordObject(piece.transform, "Settle debris");
                piece.transform.position += Vector3.up * (g - bury - b.min.y);
            }
        }

        // Rescales the "Abandoned vehicle N" wrecks so their length matches the drivable Hound
        // (cars 1.0x, vans 1.12x of the Hound's length). Each wreck keeps its ground contact point.
        [MenuItem("Alpha Project/Environment/Near-Future/Scale Abandoned Vehicles To Hound")]
        public static void ScaleAbandonedVehiclesToHound()
        {
            Scene scene = NfRequireScene();
            Transform[] all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
            Transform hound = all.FirstOrDefault(t => t.name == "hound v.4 drivable") ??
                              all.FirstOrDefault(t => t.name.StartsWith("hound", StringComparison.OrdinalIgnoreCase) && t.parent == null);
            if (hound == null) throw new InvalidOperationException("Hound vehicle not found in the scene.");
            float houndLength = NfVehicleLength(hound);
            if (houndLength <= .5f) throw new InvalidOperationException("Could not measure the Hound.");
            NfBackupScene(scene);
            var report = new StringBuilder("Abandoned vehicles scaled to Hound length " + houndLength.ToString("F2") + "m\nBackup: " + nfBackup + "\n");
            int count = 0;
            // Older wrecks are named "Abandoned vehicle N"; the road dressing puts its wrecks as
            // "Car N" wrappers under "13 Road Dressing/Abandoned Vehicles" (scale the wrapper, not the prefab).
            var wrecks = all.Where(t => t.name.StartsWith("Abandoned vehicle ", StringComparison.OrdinalIgnoreCase) ||
                                        (t.parent != null && t.parent.name == "Abandoned Vehicles")).Distinct().ToArray();
            foreach (Transform wreck in wrecks)
            {
                float length = NfVehicleLength(wreck);
                if (length <= .1f) continue;
                bool van = wreck.GetComponentsInChildren<Transform>(true).Any(t => t.name.IndexOf("Van", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                                                     t.name.IndexOf("Truck", StringComparison.OrdinalIgnoreCase) >= 0);
                float target = houndLength * (van ? 1.12f : 1f);
                float factor = target / length;
                if (Mathf.Abs(factor - 1f) < .03f) { report.AppendLine("OK " + wreck.name + " length=" + length.ToString("F2")); continue; }
                Bounds before = CombinedBounds(wreck.gameObject);
                Vector3 foot = new Vector3(before.center.x, before.min.y, before.center.z);
                Undo.RecordObject(wreck, "Scale abandoned vehicle");
                wreck.localScale *= factor;
                Bounds after = CombinedBounds(wreck.gameObject);
                wreck.position += foot - new Vector3(after.center.x, after.min.y, after.center.z);
                if (PrefabUtility.IsPartOfPrefabInstance(wreck)) PrefabUtility.RecordPrefabInstancePropertyModifications(wreck);
                count++;
                report.AppendLine("SCALE " + wreck.name + (van ? " (van)" : " (car)") + " length " + length.ToString("F2") + " -> " + target.ToString("F2") +
                                  " (x" + factor.ToString("F2") + ")");
            }
            report.AppendLine("TOTAL scaled=" + count);
            NfSave(scene, "scale-vehicles.txt", report);
            Debug.Log("Scaled " + count + " abandoned vehicles to the Hound's size.");
        }

        // Longest horizontal side of a vehicle measured in its own orientation, in metres.
        private static float NfVehicleLength(Transform vehicle)
        {
            var renderers = vehicle.GetComponentsInChildren<MeshRenderer>(true)
                .Where(r => r.enabled && r.GetComponent<MeshFilter>() != null && !r.name.ToLowerInvariant().Contains("smoke")).ToArray();
            if (!NfLocalBounds(vehicle, renderers, out Bounds local)) return 0f;
            Vector3 scale = vehicle.lossyScale;
            return Mathf.Max(local.size.x * Mathf.Abs(scale.x), local.size.z * Mathf.Abs(scale.z));
        }

        // Re-seats the near-future kit on every cabin against the real cabin meshes:
        // rooftop units are lowered onto the roof surface, and on collapsed houses any trim, canopy,
        // sign or frame piece that no longer touches a wall or roof falls to the ground as debris,
        // while the corner columns are snapped off at a broken height.
        [MenuItem("Alpha Project/Environment/Near-Future/Fix Floating Kit Parts")]
        public static void FixFloatingKitParts()
        {
            Scene scene = NfRequireScene();
            NfBackupScene(scene);
            var report = new StringBuilder("Fix floating kit parts\nBackup: " + nfBackup + "\n");
            int seated = 0, fallen = 0, columns = 0;
            var cabins = new List<KeyValuePair<Transform, bool>>();
            GameObject houses = GameObject.Find(RootName);
            if (houses != null) foreach (Transform h in NfHouses(houses)) cabins.Add(new KeyValuePair<Transform, bool>(h, false));
            GameObject ruins = GameObject.Find(NfRuinsRoot);
            if (ruins != null)
                foreach (Transform wrapper in ruins.transform.Cast<Transform>().SelectMany(g => g.Cast<Transform>()).ToArray())
                    if (wrapper.childCount > 0) cabins.Add(new KeyValuePair<Transform, bool>(wrapper.GetChild(0), true));

            foreach (var entry in cabins)
            {
                Transform cabin = entry.Key;
                bool ruined = entry.Value;
                Transform kit = cabin.Find(NfKitName);
                if (kit == null) continue;
                Renderer[] parts = NfCabinRenderers(cabin);
                var partSet = new HashSet<Transform>(parts.Select(r => r.transform));
                var temporary = new List<Collider>();
                foreach (Renderer part in parts)
                {
                    if (part.GetComponent<Collider>() != null) continue;
                    var filter = part.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;
                    var mc = part.gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = filter.sharedMesh;
                    temporary.Add(mc);
                }
                Physics.SyncTransforms();
                try
                {
                    Transform rooftop = kit.Find("Rooftop Unit");
                    if (rooftop != null && NfSeatOnCabin(rooftop, partSet, cabin)) seated++;

                    if (ruined)
                    {
                        Transform frame = kit.Find("Metal Frame");
                        var rng = new Random((cabin.parent != null ? cabin.parent.name : cabin.name).GetHashCode() & 0x7fffffff);
                        if (frame != null)
                            foreach (Transform column in frame.Cast<Transform>().Where(t => t.name == "Corner Column").ToArray())
                            {
                                Renderer r = column.GetComponent<Renderer>();
                                float bottom = r.bounds.min.y;
                                Undo.RecordObject(column, "Break column");
                                column.localScale = new Vector3(column.localScale.x, column.localScale.y * NfRange(rng, .3f, .75f), column.localScale.z);
                                column.position += Vector3.up * (bottom - r.bounds.min.y);
                                columns++;
                            }
                        foreach (string groupName in new[] { "Neon Trim", "Glass Canopy", "Blade Sign" })
                        {
                            Transform group = kit.Find(groupName);
                            if (group == null) continue;
                            foreach (Renderer piece in group.GetComponentsInChildren<Renderer>().ToArray())
                            {
                                Bounds b = piece.bounds;
                                bool supported = Physics.OverlapBox(b.center, b.extents + Vector3.one * .25f, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)
                                    .Any(c => partSet.Contains(c.transform));
                                if (supported) continue;
                                NfDropAsDebris(piece.transform, cabin, rng);
                                fallen++;
                            }
                        }
                    }
                }
                finally
                {
                    foreach (Collider c in temporary) Object.DestroyImmediate(c);
                }
            }
            report.AppendLine("Rooftop units seated=" + seated + " unsupported pieces dropped=" + fallen + " columns broken=" + columns);
            NfSave(scene, "fix-kits.txt", report);
            Debug.Log(report.ToString());
        }

        // Lowers (or raises) a group so its lowest renderer rests on the cabin's roof/walls under it.
        // With nothing under it (roof gone), the group drops to the ground instead.
        private static bool NfSeatOnCabin(Transform group, HashSet<Transform> partSet, Transform cabin)
        {
            Renderer[] renderers = group.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return false;
            Renderer body = renderers.FirstOrDefault(r => r.name == "Unit Housing") ?? renderers[0];
            Bounds b = body.bounds;
            float top = float.MinValue;
            foreach (Vector3 offset in new[] { Vector3.zero, new Vector3(b.extents.x, 0, b.extents.z), new Vector3(-b.extents.x, 0, b.extents.z),
                                               new Vector3(b.extents.x, 0, -b.extents.z), new Vector3(-b.extents.x, 0, -b.extents.z) })
            {
                Vector3 origin = new Vector3(b.center.x + offset.x * .8f, b.max.y + 20f, b.center.z + offset.z * .8f);
                foreach (RaycastHit hit in Physics.RaycastAll(origin, Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore))
                    if (partSet.Contains(hit.collider.transform)) top = Mathf.Max(top, hit.point.y);
            }
            Undo.RecordObject(group, "Seat rooftop unit");
            if (top == float.MinValue)
            {
                float ground = NfGroundUnder(b.center + Vector3.up * 5f, cabin);
                if (ground == float.MinValue) return false;
                group.position += Vector3.up * (ground - b.min.y - .05f);
                return true;
            }
            float delta = top - b.min.y - .04f; // sink slightly so it reads as bolted on
            if (Mathf.Abs(delta) < .02f) return false;
            group.position += Vector3.up * delta;
            return true;
        }

        // Lays an unsupported decoration piece on the ground beside the house, slightly tilted.
        private static void NfDropAsDebris(Transform piece, Transform cabin, Random rng)
        {
            Undo.RecordObject(piece, "Drop loose piece");
            Vector3 size = Vector3.Scale(piece.localScale, piece.parent != null ? piece.parent.lossyScale : Vector3.one);
            bool tall = size.y > Mathf.Max(size.x, size.z);
            piece.rotation = Quaternion.Euler(tall ? 90f - NfRange(rng, 0f, 12f) : NfRange(rng, -10f, 10f), NfRange(rng, 0f, 360f), NfRange(rng, -10f, 10f));
            Bounds b = piece.GetComponent<Renderer>().bounds;
            float ground = NfGroundUnder(new Vector3(b.center.x, b.max.y + 5f, b.center.z), cabin);
            if (ground == float.MinValue) return;
            piece.position += Vector3.up * (ground - b.min.y - .02f);
        }

        [MenuItem("Alpha Project/Environment/Near-Future/Revert Roadside House Style")]
        public static void RevertNearFutureStyle()
        {
            Scene scene = NfRequireScene();
            GameObject root = GameObject.Find(RootName);
            if (root == null) return;
            NfBackupScene(scene);
            Material original = CabinMaterial();
            int count = 0;
            foreach (Transform house in NfHouses(root))
            {
                Transform kit = house.Find(NfKitName);
                if (kit == null) continue;
                Undo.DestroyObjectImmediate(kit.gameObject);
                SetCabinMaterial(house.gameObject, original);
                count++;
            }
            NfSave(scene, "revert-style.txt", new StringBuilder("Reverted " + count + " houses\nBackup: " + nfBackup + "\n"));
        }

        [MenuItem("Alpha Project/Environment/Near-Future/Remove Exploration Town Street")]
        public static void RemoveExplorationTown() { NfRemoveRoot(NfTownRoot); }

        [MenuItem("Alpha Project/Environment/Near-Future/Remove Ruined Near-Future Houses")]
        public static void RemoveRuinedNearFutureHouses() { NfRemoveRoot(NfRuinsRoot); }

        [MenuItem("Alpha Project/Environment/Near-Future/Frame Town In Scene View")]
        public static void NfFrameTown() { NfFrame(NfTownRoot); }

        private static void NfRemoveRoot(string name)
        {
            Scene scene = NfRequireScene();
            GameObject root = GameObject.Find(name);
            if (root == null) return;
            NfBackupScene(scene);
            Undo.DestroyObjectImmediate(root);
            NfSave(scene, "remove.txt", new StringBuilder("Removed " + name + "\nBackup: " + nfBackup + "\n"));
        }

        // ------------------------------------------------------------------ scene helpers

        private static Scene NfRequireScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open ExplorationBlockout in edit mode first.");
            return scene;
        }

        private static void NfBackupScene(Scene scene)
        {
            if (nfBackup != null && File.Exists(nfBackup)) return;
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene before the backup.");
            string folder = "Backups/NearFutureBuildings_" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(folder);
            nfBackup = folder + "/ExplorationBlockout.unity";
            File.Copy(ScenePath, nfBackup, true);
        }

        private static void NfSave(Scene scene, string reportName, StringBuilder report)
        {
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene.");
            Directory.CreateDirectory(NfReportFolder);
            File.WriteAllText(NfReportFolder + "/" + reportName, report.ToString());
        }

        private static IEnumerable<Transform> NfHouses(GameObject root)
        {
            return root.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.StartsWith("Permanent House ") && t.parent != null && t.parent.parent == root.transform)
                .ToArray();
        }

        private static void NfFrame(string rootName)
        {
            GameObject root = GameObject.Find(rootName);
            if (root == null || root.GetComponentsInChildren<Renderer>().Length == 0 || SceneView.lastActiveSceneView == null) return;
            Bounds bounds = CombinedBounds(root);
            Selection.activeGameObject = root;
            SceneView.lastActiveSceneView.LookAt(bounds.center, Quaternion.Euler(40, -35, 0), Mathf.Min(bounds.size.magnitude * .45f, 220f));
            SceneView.RepaintAll();
        }

        private sealed class NfContext
        {
            public SplineContainer container;
            public float[] widths;
            public List<RoadSegment> roads;
            public List<Bounds> occupied = new List<Bounds>();
            public Vector2[] trees;
            public Renderer[] areas;
        }

        private static NfContext NfBuildContext(Scene scene)
        {
            var ctx = new NfContext();
            Transform[] all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
            var network = all.Select(t => t.GetComponent<SplineRoadNetwork>()).FirstOrDefault(n => n != null);
            if (network == null) throw new InvalidOperationException("Road network missing.");
            ctx.container = network.GetComponent<SplineContainer>();
            ctx.roads = RoadSegments(network, ctx.container);
            var widths = new SerializedObject(network).FindProperty("splineWidths");
            ctx.widths = new float[ctx.container.Splines.Count];
            for (int i = 0; i < ctx.widths.Length; i++)
                ctx.widths[i] = widths != null && i < widths.arraySize ? widths.GetArrayElementAtIndex(i).floatValue : 9f;
            ctx.areas = all.Select(t => t.GetComponent<Renderer>()).Where(r => r != null &&
                r.name.IndexOf("area", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            ctx.trees = Terrain.activeTerrains.SelectMany(terrain => terrain.terrainData.treeInstances.Select(tree =>
            {
                Vector3 world = terrain.transform.position + Vector3.Scale(tree.position, terrain.terrainData.size);
                return new Vector2(world.x, world.z);
            })).ToArray();
            Transform roadRoot = network.transform;
            foreach (Renderer r in all.Select(t => t.GetComponent<Renderer>()).Where(x => x != null))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (ctx.areas.Contains(r)) continue;
                if (r.transform.IsChildOf(roadRoot)) continue;
                Transform top = r.transform.root;
                if (top.name == "Player" || top.name == "road" || top.name == NfTownRoot || top.name == NfRuinsRoot) continue;
                Bounds b = r.bounds;
                if (b.size.y < .3f || b.size.x > 60f || b.size.z > 60f) continue; // skip flat ground and big merged meshes
                ctx.occupied.Add(b);
            }
            return ctx;
        }

        private static Bounds NfExplorationArea(NfContext ctx)
        {
            GameObject map = GameObject.Find("Exploration Map");
            Renderer best = null;
            if (map != null)
                foreach (Renderer r in map.GetComponentsInChildren<Renderer>(true))
                    if (r.name == "area" && (best == null || r.bounds.size.x * r.bounds.size.z > best.bounds.size.x * best.bounds.size.z)) best = r;
            if (best != null) return best.bounds;
            // Guess from the last audit when the area marker is missing.
            return new Bounds(new Vector3(191.1f, 0, 681.4f), new Vector3(290.6f, 1, 290.6f));
        }

        private static Bounds NfShrink(Bounds b, float m)
        {
            Vector3 size = b.size - new Vector3(m * 2, 0, m * 2);
            return new Bounds(b.center, new Vector3(Mathf.Max(0, size.x), b.size.y, Mathf.Max(0, size.z)));
        }

        private static List<Vector2> NfSamplePolyline(SplineContainer container, int spline, float step)
        {
            var result = new List<Vector2>();
            float length = container.CalculateLength(spline);
            int count = Mathf.Max(2, Mathf.CeilToInt(length / step));
            for (int i = 0; i <= count; i++)
            {
                Vector3 p = container.transform.TransformPoint((Vector3)container.Splines[spline].EvaluatePosition(i / (float)count));
                result.Add(new Vector2(p.x, p.z));
            }
            return result;
        }

        private static float NfGroundAt(NfContext ctx, Vector2 p)
        {
            float h = Ground(p);
            foreach (Renderer area in ctx.areas)
                if (area.enabled && InsideArea(area, p)) h = Mathf.Max(h, area.bounds.center.y);
            return h;
        }

        private static string NfTownSiteIssue(NfContext ctx, Bounds area, Vector2 centre, Vector2 forward, float w, float d,
            out float baseY, out float slope, out Bounds aabb)
        {
            baseY = 0; slope = 0; aabb = default;
            Vector2 right = new Vector2(forward.y, -forward.x);
            var samples = new List<Vector2>();
            foreach (float x in new[] { -.5f, 0f, .5f })
            foreach (float z in new[] { -.5f, 0f, .5f })
                samples.Add(centre + right * (x * (w + 1f)) + forward * (z * (d + 1f)));
            // A wide awning and sidewalk in front of the building.
            samples.Add(centre + forward * (d * .5f + 1.6f));
            foreach (Vector2 s in samples)
            {
                if (!ContainsXZ(area, s)) return "outside exploration area";
                foreach (RoadSegment r in ctx.roads)
                    if (Vector2.Distance(s, Closest(s, r.a, r.b)) - r.radius < 1.8f) return "road or junction too close";
            }
            float minX = samples.Min(s => s.x), maxX = samples.Max(s => s.x), minZ = samples.Min(s => s.y), maxZ = samples.Max(s => s.y);
            aabb = new Bounds(new Vector3((minX + maxX) * .5f, 5, (minZ + maxZ) * .5f), new Vector3(maxX - minX, 10, maxZ - minZ));
            if (NearBounds(aabb, ctx.occupied, 2f)) return "existing building or prop";
            Bounds treeBox = aabb; treeBox.Expand(new Vector3(3f, 0, 3f));
            if (ctx.trees.Any(t => ContainsXZ(treeBox, t))) return "tree in footprint";
            float lo = float.MaxValue, hi = float.MinValue;
            try
            {
                foreach (Vector2 s in samples)
                {
                    float h = NfGroundAt(ctx, s);
                    lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
                }
            }
            catch (InvalidOperationException) { return "outside terrain"; }
            slope = hi - lo;
            if (slope > 1.8f) return "ground too steep";
            baseY = lo; // the foundation is raised by the slope so no corner floats
            return null;
        }

        // ------------------------------------------------------------------ materials

        private static NfMaterials NfLoadMaterials()
        {
            NfEnsureFolder(NfFolder);
            NfEnsureFolder(NfFolder + "/Materials");
            Material cabin = CabinMaterial();
            Texture atlas = cabin != null ? cabin.GetTexture("_BaseMap") : null;
            var m = new NfMaterials
            {
                panel = NfMat("NF Clean Panel", new Color(.82f, .86f, .9f), .3f, .5f, atlas),
                roof = NfMat("NF Metal Roof", new Color(.38f, .42f, .47f), .65f, .55f, atlas),
                metal = NfMat("NF Brushed Metal", new Color(.62f, .65f, .68f), .85f, .6f),
                darkMetal = NfMat("NF Dark Metal", new Color(.13f, .14f, .16f), .8f, .5f),
                glass = NfMat("NF Glass", new Color(.45f, .72f, .86f, .32f), .1f, .95f, null, null, true),
                windowDark = NfMat("NF Window Dark", new Color(.07f, .11f, .16f), .4f, .92f),
                windowLit = NfMat("NF Window Lit", new Color(.95f, .78f, .45f), 0f, .8f, null, new Color(1f, .7f, .35f) * 1.6f),
                shopGlow = NfMat("NF Shop Interior Glow", new Color(.25f, .35f, .4f), 0f, .4f, null, new Color(.4f, .8f, 1f) * .9f),
                solar = NfMat("NF Solar Panel", new Color(.05f, .09f, .2f), .6f, .88f),
                neonCyan = NfMat("NF Neon Cyan", new Color(.2f, .95f, 1f), 0f, .8f, null, new Color(.1f, .9f, 1f) * 4f),
                neonAmber = NfMat("NF Neon Amber", new Color(1f, .62f, .15f), 0f, .8f, null, new Color(1f, .55f, .1f) * 3.5f),
                neonMagenta = NfMat("NF Neon Magenta", new Color(1f, .25f, .75f), 0f, .8f, null, new Color(1f, .15f, .7f) * 3.5f),
                neonRed = NfMat("NF Neon Red", new Color(1f, .15f, .1f), 0f, .8f, null, new Color(1f, .08f, .05f) * 4f),
                neonDead = NfMat("NF Neon Broken", new Color(.18f, .26f, .28f), .2f, .7f, null, new Color(.05f, .3f, .35f) * .35f),
                ruinedPanel = NfMat("NF Ruined Panel", new Color(.4f, .38f, .36f), .15f, .12f, atlas),
                ruinedRoof = NfMat("NF Ruined Roof", new Color(.24f, .22f, .21f), .35f, .15f, atlas),
                soot = NfMat("NF Soot", new Color(.06f, .055f, .05f), 0f, .05f),
                hole = NfMat("NF Broken Window Hole", new Color(.02f, .02f, .02f), 0f, 0f),
                concrete = NfMat("NF Concrete", new Color(.55f, .55f, .53f), 0f, .2f),
                debris = NfExisting("Assets/Environment/SmallRuinedDistrict/Materials/Broken Grey Concrete.mat") ??
                         NfMat("NF Debris Concrete", new Color(.42f, .41f, .39f), 0f, .1f),
                charred = NfExisting("Assets/Environment/SmallRuinedDistrict/Materials/Charred Metal.mat") ??
                          NfMat("NF Charred Metal", new Color(.12f, .1f, .09f), .5f, .2f),
                rust = NfExisting("Assets/Environment/SmallRuinedDistrict/Materials/Oxidized Steel.mat") ??
                       NfMat("NF Rust", new Color(.42f, .22f, .12f), .6f, .25f),
            };
            m.facades = new[]
            {
                NfMat("NF Facade Cream", new Color(.86f, .82f, .7f), .05f, .35f),
                NfMat("NF Facade Teal", new Color(.32f, .58f, .58f), .1f, .4f),
                NfMat("NF Facade Brick", new Color(.56f, .3f, .24f), 0f, .2f),
                NfMat("NF Facade Steel Blue", new Color(.42f, .5f, .6f), .35f, .45f),
                NfMat("NF Facade White Panel", new Color(.9f, .91f, .92f), .25f, .55f),
            };
            m.ruinedFacades = new[]
            {
                NfMat("NF Ruined Facade Cream", new Color(.5f, .47f, .4f), 0f, .1f),
                NfMat("NF Ruined Facade Teal", new Color(.22f, .33f, .32f), 0f, .1f),
                NfMat("NF Ruined Facade Brick", new Color(.34f, .2f, .17f), 0f, .08f),
                NfMat("NF Ruined Facade Steel", new Color(.27f, .3f, .33f), .3f, .15f),
            };
            m.awnings = new[]
            {
                NfMat("NF Awning Red", new Color(.7f, .16f, .12f), 0f, .3f),
                NfMat("NF Awning Teal", new Color(.12f, .5f, .52f), 0f, .3f),
                NfMat("NF Awning Yellow", new Color(.85f, .66f, .18f), 0f, .3f),
            };
            AssetDatabase.SaveAssets();
            return m;
        }

        private static Material NfExisting(string path)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            return material != null && material.shader != null && material.shader.name.StartsWith("Universal Render Pipeline/") ? material : null;
        }

        private static void NfEnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            NfEnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        private static Material NfMat(string name, Color color, float metallic, float smoothness, Texture baseMap = null,
            Color? emission = null, bool transparent = false)
        {
            string path = NfFolder + "/Materials/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material; // keep any tweaks the user made in the editor
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("URP Lit shader is missing.");
            material = new Material(shader) { name = name };
            material.SetColor("_BaseColor", color);
            if (baseMap != null) material.SetTexture("_BaseMap", baseMap);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", emission.Value);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            if (transparent)
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
            }
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        // ------------------------------------------------------------------ primitives

        private static GameObject NfPrim(PrimitiveType type, Transform parent, string name, Vector3 position, Vector3 scale,
            Material material, bool collider = false, Quaternion? rotation = null, bool shadows = true)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = rotation ?? Quaternion.identity;
            go.transform.localScale = scale;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            if (!shadows) renderer.shadowCastingMode = ShadowCastingMode.Off;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
            return go;
        }

        private static GameObject NfBox(Transform parent, string name, Vector3 position, Vector3 size, Material material,
            bool collider = false, Quaternion? rotation = null, bool shadows = true) =>
            NfPrim(PrimitiveType.Cube, parent, name, position, size, material, collider, rotation, shadows);

        private static Transform NfGroup(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static float NfRange(Random rng, float a, float b) => a + (float)rng.NextDouble() * (b - a);

        // ------------------------------------------------------------------ cabins

        private static Renderer[] NfCabinRenderers(Transform house) =>
            house.GetComponentsInChildren<Renderer>(true).Where(r => !NfInKit(r.transform, house)).ToArray();

        private static bool NfInKit(Transform t, Transform stop)
        {
            for (Transform p = t; p != null && p != stop; p = p.parent)
                if (p.name == NfKitName) return true;
            return false;
        }

        private static bool NfLocalBounds(Transform reference, IEnumerable<Renderer> renderers, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (Renderer r in renderers)
            {
                var filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                Bounds mb = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 local = reference.InverseTransformPoint(r.transform.TransformPoint(corner));
                    if (!any) { bounds = new Bounds(local, Vector3.zero); any = true; }
                    else bounds.Encapsulate(local);
                }
            }
            return any;
        }

        private static void NfSetHouseMaterials(Transform house, Material walls, Material roof, bool recordPrefab)
        {
            foreach (Renderer renderer in NfCabinRenderers(house))
            {
                var materials = renderer.sharedMaterials;
                Material use = renderer.name.IndexOf("Roof", StringComparison.OrdinalIgnoreCase) >= 0 ? roof : walls;
                for (int i = 0; i < materials.Length; i++) materials[i] = use;
                Undo.RecordObject(renderer, "Near-future materials");
                renderer.sharedMaterials = materials;
                if (recordPrefab && PrefabUtility.IsPartOfPrefabInstance(renderer))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
        }

        private static void NfPartBounds(Transform house, out Bounds all, out Bounds walls, out Bounds roof)
        {
            Renderer[] parts = NfCabinRenderers(house);
            if (!NfLocalBounds(house, parts, out all)) throw new InvalidOperationException("No cabin meshes under " + house.name);
            if (!NfLocalBounds(house, parts.Where(r => r.name.IndexOf("Wall", StringComparison.OrdinalIgnoreCase) >= 0), out walls)) walls = all;
            if (!NfLocalBounds(house, parts.Where(r => r.name.IndexOf("Roof", StringComparison.OrdinalIgnoreCase) >= 0), out roof))
                roof = new Bounds(new Vector3(all.center.x, all.max.y - .2f, all.center.z), new Vector3(all.size.x, .4f, all.size.z));
        }

        // Clean panels, emissive trim, a glass canopy, a blade sign and a rooftop unit.
        // Sizes are in cabin units (houses are scaled ~2.1x), so 0.05 is roughly 10 cm.
        private static Transform NfBuildHouseKit(Transform house, NfMaterials m, Random rng)
        {
            NfPartBounds(house, out Bounds all, out Bounds wb, out Bounds rb);
            Transform kit = NfGroup(house, NfKitName);
            const float t = .05f;
            Material[] neons = { m.neonCyan, m.neonAmber, m.neonMagenta };
            Material accent = neons[rng.Next(neons.Length)];
            float eave = wb.max.y - t;

            Transform trim = NfGroup(kit, "Neon Trim");
            NfBox(trim, "Trim Front", new Vector3(wb.center.x, eave, wb.max.z + t * .5f), new Vector3(wb.size.x + t * 2, t, t), m.neonCyan, shadows: false);
            NfBox(trim, "Trim Back", new Vector3(wb.center.x, eave, wb.min.z - t * .5f), new Vector3(wb.size.x + t * 2, t, t), m.neonCyan, shadows: false);
            NfBox(trim, "Trim Left", new Vector3(wb.min.x - t * .5f, eave, wb.center.z), new Vector3(t, t, wb.size.z + t * 2), m.neonCyan, shadows: false);
            NfBox(trim, "Trim Right", new Vector3(wb.max.x + t * .5f, eave, wb.center.z), new Vector3(t, t, wb.size.z + t * 2), m.neonCyan, shadows: false);
            NfBox(trim, "Trim Corner FL", new Vector3(wb.min.x - t, wb.center.y, wb.max.z + t), new Vector3(t * .6f, wb.size.y * .9f, t * .6f), accent, shadows: false);
            NfBox(trim, "Trim Corner FR", new Vector3(wb.max.x + t, wb.center.y, wb.max.z + t), new Vector3(t * .6f, wb.size.y * .9f, t * .6f), accent, shadows: false);

            Transform frame = NfGroup(kit, "Metal Frame");
            foreach (Vector2 c in new[] { new Vector2(wb.min.x, wb.min.z), new Vector2(wb.min.x, wb.max.z), new Vector2(wb.max.x, wb.min.z), new Vector2(wb.max.x, wb.max.z) })
                NfBox(frame, "Corner Column", new Vector3(c.x, wb.center.y, c.y), new Vector3(t * 2.4f, wb.size.y, t * 2.4f), m.metal);
            NfBox(frame, "Base Plinth", new Vector3(wb.center.x, wb.min.y + t * 1.5f, wb.center.z), new Vector3(wb.size.x + t * 4, t * 3, wb.size.z + t * 4), m.darkMetal);

            Transform canopy = NfGroup(kit, "Glass Canopy");
            float cy = wb.min.y + wb.size.y * .74f, cw = wb.size.x * .55f;
            Quaternion tilt = Quaternion.Euler(8f, 0, 0);
            NfBox(canopy, "Canopy Glass", new Vector3(wb.center.x, cy, wb.max.z + .36f), new Vector3(cw, t * .5f, .7f), m.glass, rotation: tilt, shadows: false);
            NfBox(canopy, "Canopy Edge", new Vector3(wb.center.x, cy - .05f, wb.max.z + .7f), new Vector3(cw + t, t, t), m.metal, rotation: tilt);
            NfBox(canopy, "Canopy Light", new Vector3(wb.center.x, cy - .03f, wb.max.z + .04f), new Vector3(cw * .9f, t * .5f, t), m.neonAmber, shadows: false);

            Transform sign = NfGroup(kit, "Blade Sign");
            float sy = wb.min.y + wb.size.y * .6f;
            NfBox(sign, "Sign Bracket", new Vector3(wb.max.x + .25f, sy + .48f, wb.max.z - .35f), new Vector3(.52f, t, t), m.darkMetal);
            NfBox(sign, "Sign Panel", new Vector3(wb.max.x + .27f, sy, wb.max.z - .35f), new Vector3(.42f, .85f, t), accent, shadows: false);
            NfBox(sign, "Sign Frame", new Vector3(wb.max.x + .27f, sy, wb.max.z - .35f), new Vector3(.46f, .89f, t * .5f), m.darkMetal);

            Transform rooftop = NfGroup(kit, "Rooftop Unit");
            Vector3 unit = new Vector3(rb.center.x, rb.max.y - .08f + .18f, rb.center.z - rb.size.z * .12f);
            NfBox(rooftop, "Unit Housing", unit, new Vector3(.6f, .36f, .45f), m.metal);
            NfBox(rooftop, "Unit Vent", unit + new Vector3(0, .185f, 0), new Vector3(.5f, t * .4f, .35f), m.darkMetal);
            NfBox(rooftop, "Unit Status Light", unit + new Vector3(0, 0, .23f), new Vector3(.35f, t * .6f, t * .3f), m.neonCyan, shadows: false);
            Vector3 mast = unit + new Vector3(.22f, .18f + .45f, 0);
            NfPrim(PrimitiveType.Cylinder, rooftop, "Antenna", mast, new Vector3(.04f, .45f, .04f), m.darkMetal);
            NfPrim(PrimitiveType.Sphere, rooftop, "Antenna Beacon", mast + new Vector3(0, .47f, 0), Vector3.one * .08f, m.neonRed, shadows: false);
            return kit;
        }

        // Turn a styled cabin into its collapsed twin: sagging roof, a missing and a leaning wall,
        // dead or dangling neon, debris, rebar and soot. Colliders follow the broken shapes.
        private static void NfCollapseHouse(Transform house, Transform kit, NfMaterials m, Random rng)
        {
            NfPartBounds(house, out Bounds all, out Bounds wb, out Bounds rb);
            Renderer[] parts = NfCabinRenderers(house);
            var roofs = parts.Where(r => r.name.IndexOf("Roof", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            var walls = parts.Where(r => r.name.IndexOf("Wall", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            int roofMode = rng.Next(3);
            foreach (Renderer roof in roofs)
            {
                if (roofMode == 2) { Object.DestroyImmediate(roof.gameObject); continue; }
                Vector3 pivot = roofMode == 0 ? new Vector3(rb.min.x, rb.min.y, rb.center.z) : new Vector3(rb.center.x, rb.min.y, rb.max.z);
                Vector3 axis = roofMode == 0 ? house.forward : house.right;
                roof.transform.RotateAround(house.TransformPoint(pivot), axis, roofMode == 0 ? -NfRange(rng, 20f, 28f) : NfRange(rng, 18f, 26f));
            }
            Vector3 missingSide = Vector3.forward;
            if (walls.Count > 1)
            {
                int gone = rng.Next(walls.Count);
                NfLocalBounds(house, new[] { walls[gone] }, out Bounds gb);
                missingSide = gb.center - wb.center; missingSide.y = 0;
                Object.DestroyImmediate(walls[gone].gameObject);
                walls.RemoveAt(gone);
            }
            if (walls.Count > 0)
            {
                Renderer lean = walls[rng.Next(walls.Count)];
                NfLocalBounds(house, new[] { lean }, out Bounds lb);
                Vector3 offset = lb.center - wb.center;
                float angle = NfRange(rng, 10f, 18f);
                if (Mathf.Abs(offset.x) > Mathf.Abs(offset.z))
                    lean.transform.RotateAround(house.TransformPoint(new Vector3(offset.x > 0 ? lb.max.x : lb.min.x, lb.min.y, lb.center.z)),
                        house.forward, offset.x > 0 ? -angle : angle);
                else
                    lean.transform.RotateAround(house.TransformPoint(new Vector3(lb.center.x, lb.min.y, offset.z > 0 ? lb.max.z : lb.min.z)),
                        house.right, offset.z > 0 ? angle : -angle);
            }
            foreach (Renderer part in NfCabinRenderers(house))
            {
                var filter = part.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null || part.GetComponent<Collider>() != null) continue;
                part.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
            }

            // Kit damage.
            foreach (Transform piece in kit.Find("Neon Trim").Cast<Transform>().ToArray())
            {
                if (rng.NextDouble() < .4) { Object.DestroyImmediate(piece.gameObject); continue; }
                piece.GetComponent<Renderer>().sharedMaterial = m.neonDead;
            }
            Transform dangling = kit.Find("Neon Trim").childCount > 0 ? kit.Find("Neon Trim").GetChild(0) : null;
            if (dangling != null) dangling.RotateAround(dangling.position + dangling.right * dangling.lossyScale.x * .45f, house.forward, 28f);
            Transform canopy = kit.Find("Glass Canopy");
            Object.DestroyImmediate(canopy.Find("Canopy Glass").gameObject);
            canopy.Find("Canopy Light").GetComponent<Renderer>().sharedMaterial = m.neonDead;
            Transform edge = canopy.Find("Canopy Edge");
            edge.RotateAround(edge.position - edge.right * edge.lossyScale.x * .5f, house.forward, -22f);
            Transform sign = kit.Find("Blade Sign");
            sign.Find("Sign Panel").GetComponent<Renderer>().sharedMaterial = m.neonDead;
            sign.RotateAround(house.TransformPoint(new Vector3(wb.max.x, wb.min.y + wb.size.y * .6f + .48f, wb.max.z - .35f)), house.forward, -14f);
            Transform rooftop = kit.Find("Rooftop Unit");
            if (roofMode == 2) rooftop.localPosition = new Vector3(0, -(rb.max.y - wb.min.y) + .2f, 0) + new Vector3(missingSide.x, 0, missingSide.z).normalized * .9f;
            else rooftop.RotateAround(house.TransformPoint(rb.center), house.right, 18f);
            foreach (Renderer r in rooftop.GetComponentsInChildren<Renderer>())
                r.sharedMaterial = r.name.Contains("Light") || r.name.Contains("Beacon") ? m.neonDead : m.charred;
            Transform antenna = rooftop.Find("Antenna");
            if (antenna != null) antenna.RotateAround(antenna.position - antenna.up * antenna.lossyScale.y, house.right, 38f);
            foreach (Renderer r in kit.Find("Metal Frame").GetComponentsInChildren<Renderer>()) r.sharedMaterial = m.charred;

            // Debris, planks and rebar, concentrated on the side with the missing wall.
            Transform rubble = NfGroup(kit, "Collapse Debris");
            float floor = all.min.y;
            Vector3 heap = wb.center + Vector3.Scale(missingSide.normalized, new Vector3(wb.extents.x, 0, wb.extents.z)) * .9f;
            Material[] debrisMats = { m.debris, m.ruinedPanel, m.charred, m.ruinedRoof };
            for (int i = 0; i < 22; i++)
            {
                bool near = i < 14;
                float s = NfRange(rng, .12f, near ? .55f : .3f);
                Vector3 p = near
                    ? heap + new Vector3(NfRange(rng, -1.1f, 1.1f), 0, NfRange(rng, -1.1f, 1.1f))
                    : new Vector3(NfRange(rng, wb.min.x - .9f, wb.max.x + .9f), 0, NfRange(rng, wb.min.z - .9f, wb.max.z + .9f));
                p.y = floor + s * .3f;
                var chunk = NfBox(rubble, "Debris Chunk", p, new Vector3(s, s * NfRange(rng, .4f, 1f), s * NfRange(rng, .6f, 1.3f)),
                    debrisMats[rng.Next(debrisMats.Length)], s > .38f, Quaternion.Euler(NfRange(rng, -30, 30), NfRange(rng, 0, 360), NfRange(rng, -30, 30)));
                chunk.name = s > .38f ? "Debris Block" : "Debris Chunk";
            }
            for (int i = 0; i < 6; i++)
                NfBox(rubble, "Fallen Panel", new Vector3(heap.x + NfRange(rng, -1.2f, 1.2f), floor + .12f, heap.z + NfRange(rng, -1.2f, 1.2f)),
                    new Vector3(NfRange(rng, .8f, 1.4f), .04f, NfRange(rng, .14f, .3f)), i % 2 == 0 ? m.ruinedPanel : m.rust, false,
                    Quaternion.Euler(NfRange(rng, -35, 35), NfRange(rng, 0, 360), NfRange(rng, -20, 20)));
            for (int i = 0; i < 5; i++)
                NfPrim(PrimitiveType.Cylinder, rubble, "Rebar", heap + new Vector3(NfRange(rng, -.8f, .8f), 0, NfRange(rng, -.8f, .8f)) + Vector3.up * (floor + .35f - heap.y),
                    new Vector3(.025f, NfRange(rng, .3f, .55f), .025f), m.rust, false,
                    Quaternion.Euler(NfRange(rng, -40, 40), NfRange(rng, 0, 360), NfRange(rng, -40, 40)), false);
            NfPrim(PrimitiveType.Cylinder, rubble, "Soot Stain", new Vector3(wb.center.x, floor + .012f, wb.center.z),
                new Vector3(wb.size.x * 1.3f, .004f, wb.size.z * 1.3f), m.soot, false, null, false);
        }

        // ------------------------------------------------------------------ town buildings

        // A 2-3 storey near-future building, built in local metres: ground at y=0, front facing +Z.
        private static void NfTownBuilding(Transform lot, NfMaterials m, Random rng, float w, float d, int floors, bool ruined, float slope)
        {
            const float storey = 3.4f;
            float plinth = .45f + slope;
            float baseY = plinth - .1f;
            Material facade = ruined ? m.ruinedFacades[rng.Next(m.ruinedFacades.Length)] : m.facades[rng.Next(m.facades.Length)];
            Material ground = ruined ? m.ruinedFacades[rng.Next(m.ruinedFacades.Length)] : m.concrete;
            Material[] neons = { m.neonCyan, m.neonAmber, m.neonMagenta, m.neonRed };
            Material neon = ruined ? m.neonDead : neons[rng.Next(neons.Length)];
            Material awning = ruined ? m.charred : m.awnings[rng.Next(m.awnings.Length)];
            Transform body = NfGroup(lot, "Structure");
            Transform details = NfGroup(lot, "Details");

            NfBox(body, "Foundation", new Vector3(0, plinth * .5f - .25f, 0), new Vector3(w + .8f, plinth + .5f, d + .8f), m.concrete, true);
            NfBox(body, "Front Step", new Vector3(w * .5f - 1.3f, plinth * .5f - .25f, d * .5f + .75f), new Vector3(1.8f, plinth + .3f, .7f), m.concrete, true);
            int solidFloors = ruined ? floors - 1 : floors;
            for (int f = 0; f < solidFloors; f++)
            {
                float y0 = baseY + f * storey;
                NfBox(body, f == 0 ? "Ground Floor" : "Floor " + (f + 1), new Vector3(0, y0 + storey * .5f, 0), new Vector3(w, storey, d), f == 0 ? ground : facade, true);
                NfBox(details, "Floor Band", new Vector3(0, y0 + storey, 0), new Vector3(w + .3f, .22f, d + .3f), ruined ? m.charred : m.metal);
            }

            // Ground floor shop front.
            float shopW = w - 3.4f;
            float shopX = -1f;
            if (ruined)
            {
                NfBox(details, "Smashed Shop Window", new Vector3(shopX, baseY + 1.45f, d * .5f + .02f), new Vector3(shopW, 2.3f, .06f), m.hole);
                NfBox(details, "Doorway", new Vector3(w * .5f - 1.3f, baseY + 1.15f, d * .5f + .02f), new Vector3(1.2f, 2.2f, .06f), m.hole);
            }
            else
            {
                NfBox(details, "Shop Interior Glow", new Vector3(shopX, baseY + 1.45f, d * .5f + .01f), new Vector3(shopW - .1f, 2.2f, .04f), m.shopGlow, shadows: false);
                NfBox(details, "Shop Glass", new Vector3(shopX, baseY + 1.45f, d * .5f + .1f), new Vector3(shopW, 2.3f, .06f), m.glass, shadows: false);
                NfBox(details, "Shop Frame Top", new Vector3(shopX, baseY + 2.65f, d * .5f + .1f), new Vector3(shopW + .2f, .12f, .14f), m.metal);
                NfBox(details, "Shop Frame Bottom", new Vector3(shopX, baseY + .25f, d * .5f + .1f), new Vector3(shopW + .2f, .12f, .14f), m.metal);
                NfBox(details, "Door", new Vector3(w * .5f - 1.3f, baseY + 1.15f, d * .5f + .04f), new Vector3(1.2f, 2.2f, .08f), m.darkMetal);
                NfBox(details, "Door Light", new Vector3(w * .5f - 1.3f, baseY + 2.4f, d * .5f + .1f), new Vector3(1f, .06f, .06f), neon, shadows: false);
            }
            Quaternion awningTilt = ruined ? Quaternion.Euler(34f, 0, NfRange(rng, -12f, 12f)) : Quaternion.Euler(14f, 0, 0);
            NfBox(details, "Awning", new Vector3(shopX, baseY + 3.0f - (ruined ? .35f : 0), d * .5f + .75f), new Vector3(ruined ? shopW * .6f : shopW + .6f, .07f, 1.5f), awning, false, awningTilt);
            NfBox(details, "Sign Backing", new Vector3(shopX, baseY + storey + .12f, d * .5f + .27f), new Vector3(shopW * .75f + .15f, .85f, .08f), m.darkMetal);
            NfBox(details, "Neon Sign", new Vector3(shopX, baseY + storey + .12f, d * .5f + .33f), new Vector3(shopW * .75f, .7f, .06f), neon, false,
                ruined ? Quaternion.Euler(0, 0, NfRange(rng, -8f, 8f)) : (Quaternion?)null, false);

            // Upper floor windows on the front and sides.
            for (int f = 1; f < floors; f++)
            {
                float y = baseY + f * storey + 1.75f;
                bool brokenFloor = ruined && f == floors - 1;
                if (brokenFloor) break; // the top floor of a ruin is built as broken walls below
                int frontCount = Mathf.Max(2, Mathf.FloorToInt(w / 2.6f));
                for (int i = 0; i < frontCount; i++)
                {
                    float x = -w * .5f + w * (i + .5f) / frontCount;
                    Material glass = ruined ? (rng.NextDouble() < .65 ? m.hole : m.windowDark) : (rng.NextDouble() < .3 ? m.windowLit : m.windowDark);
                    NfBox(details, "Window", new Vector3(x, y, d * .5f + .04f), new Vector3(1.3f, 1.6f, .1f), glass, shadows: false);
                    NfBox(details, "Window Sill", new Vector3(x, y - .86f, d * .5f + .1f), new Vector3(1.5f, .08f, .2f), ruined ? m.charred : m.metal);
                }
                int sideCount = Mathf.Max(1, Mathf.FloorToInt(d / 3f));
                foreach (float sx in new[] { -1f, 1f })
                    for (int i = 0; i < sideCount; i++)
                    {
                        float z = -d * .5f + d * (i + .5f) / sideCount;
                        Material glass = ruined ? m.hole : (rng.NextDouble() < .25 ? m.windowLit : m.windowDark);
                        NfBox(details, "Side Window", new Vector3(sx * (w * .5f + .04f), y, z), new Vector3(.1f, 1.5f, 1.2f), glass, shadows: false);
                    }
            }

            float roofY = baseY + solidFloors * storey;
            if (!ruined)
            {
                // Parapet with a neon cap line on the street side.
                NfBox(body, "Parapet Front", new Vector3(0, roofY + .45f, d * .5f - .12f), new Vector3(w, .9f, .25f), facade, true);
                NfBox(body, "Parapet Back", new Vector3(0, roofY + .45f, -d * .5f + .12f), new Vector3(w, .9f, .25f), facade, true);
                NfBox(body, "Parapet Left", new Vector3(-w * .5f + .12f, roofY + .45f, 0), new Vector3(.25f, .9f, d), facade, true);
                NfBox(body, "Parapet Right", new Vector3(w * .5f - .12f, roofY + .45f, 0), new Vector3(.25f, .9f, d), facade, true);
                NfBox(details, "Parapet Neon", new Vector3(0, roofY + .92f, d * .5f - .02f), new Vector3(w, .06f, .06f), m.neonCyan, shadows: false);
                Transform roof = NfGroup(details, "Rooftop");
                int units = 1 + rng.Next(3);
                for (int i = 0; i < units; i++)
                    NfBox(roof, "AC Unit", new Vector3(NfRange(rng, -w * .3f, w * .3f), roofY + .4f, NfRange(rng, -d * .3f, 0)), new Vector3(1.2f, .8f, 1f), m.metal);
                if (rng.NextDouble() < .5)
                {
                    Vector3 tank = new Vector3(w * .3f, roofY, -d * .25f);
                    for (int i = 0; i < 4; i++)
                        NfBox(roof, "Tank Leg", tank + new Vector3(i % 2 == 0 ? -.6f : .6f, .6f, i < 2 ? -.6f : .6f), new Vector3(.1f, 1.2f, .1f), m.darkMetal);
                    NfPrim(PrimitiveType.Cylinder, roof, "Water Tank", tank + new Vector3(0, 2.1f, 0), new Vector3(1.8f, .9f, 1.8f), m.metal);
                }
                else
                {
                    for (int i = 0; i < 3; i++)
                        NfBox(roof, "Solar Panel", new Vector3(-w * .25f + i * 1.6f, roofY + .45f, -d * .2f), new Vector3(1.4f, .05f, 2.2f), m.solar, false, Quaternion.Euler(-20f, 0, 0));
                }
                Vector3 mast = new Vector3(-w * .35f, roofY + 1.6f, -d * .3f);
                NfPrim(PrimitiveType.Cylinder, roof, "Antenna Mast", mast, new Vector3(.08f, 1.6f, .08f), m.darkMetal);
                NfPrim(PrimitiveType.Sphere, roof, "Antenna Beacon", mast + new Vector3(0, 1.65f, 0), Vector3.one * .18f, m.neonRed, false, null, false);
                if (rng.NextDouble() < .35)
                {
                    float bw = w * .6f;
                    NfBox(roof, "Billboard Post L", new Vector3(-bw * .4f, roofY + 1.3f, -d * .5f + .5f), new Vector3(.15f, 2.6f, .15f), m.darkMetal);
                    NfBox(roof, "Billboard Post R", new Vector3(bw * .4f, roofY + 1.3f, -d * .5f + .5f), new Vector3(.15f, 2.6f, .15f), m.darkMetal);
                    NfBox(roof, "Billboard", new Vector3(0, roofY + 2.6f, -d * .5f + .62f), new Vector3(bw, 2f, .12f), neons[rng.Next(neons.Length)], false, null, false);
                }
                if (rng.NextDouble() < .5)
                    NfBox(details, "Vertical Neon Sign", new Vector3(-w * .5f + .8f, baseY + storey + (floors - 1) * storey * .5f, d * .5f + .6f),
                        new Vector3(.18f, (floors - 1) * storey * .8f, 1f), neons[rng.Next(neons.Length)], false, null, false);
                return;
            }

            // Ruin: the top storey is a ring of broken wall segments, part of the slab has dropped inside.
            Transform broken = NfGroup(body, "Broken Top Floor");
            NfBox(broken, "Remaining Slab", new Vector3(-w * .15f, roofY + .12f, -d * .1f), new Vector3(w * .7f, .24f, d * .8f), m.concrete, true);
            NfBox(broken, "Fallen Slab", new Vector3(w * .28f, roofY - 1.1f, d * .1f), new Vector3(w * .4f, .24f, d * .7f), m.concrete, true, Quaternion.Euler(0, 0, -24f));
            void WallRun(Vector3 from, Vector3 to, int pieces, bool alongX)
            {
                for (int i = 0; i < pieces; i++)
                {
                    if (rng.NextDouble() < .22) continue;
                    float h = storey * NfRange(rng, .25f, 1f);
                    Vector3 c = Vector3.Lerp(from, to, (i + .5f) / pieces);
                    float len = Vector3.Distance(from, to) / pieces * NfRange(rng, .75f, 1f);
                    Vector3 size = alongX ? new Vector3(len, h, .35f) : new Vector3(.35f, h, len);
                    NfBox(broken, "Broken Wall", new Vector3(c.x, roofY + h * .5f, c.z), size, facade, true);
                    if (rng.NextDouble() < .55)
                        NfPrim(PrimitiveType.Cylinder, broken, "Rebar", new Vector3(c.x + NfRange(rng, -.4f, .4f), roofY + h + .35f, c.z),
                            new Vector3(.05f, .4f, .05f), m.rust, false, Quaternion.Euler(NfRange(rng, -20, 20), 0, NfRange(rng, -20, 20)), false);
                }
            }
            WallRun(new Vector3(-w * .5f + .18f, 0, d * .5f - .18f), new Vector3(w * .5f - .18f, 0, d * .5f - .18f), 4, true);
            WallRun(new Vector3(-w * .5f + .18f, 0, -d * .5f + .18f), new Vector3(w * .5f - .18f, 0, -d * .5f + .18f), 4, true);
            WallRun(new Vector3(-w * .5f + .18f, 0, -d * .5f + .18f), new Vector3(-w * .5f + .18f, 0, d * .5f - .18f), 3, false);
            WallRun(new Vector3(w * .5f - .18f, 0, -d * .5f + .18f), new Vector3(w * .5f - .18f, 0, d * .5f - .18f), 3, false);

            // Scorch marks and a debris skirt around the base, heavier at one front corner.
            for (int i = 0; i < 3; i++)
                NfBox(details, "Scorch Mark", new Vector3(NfRange(rng, -w * .4f, w * .4f), baseY + NfRange(rng, 2.5f, roofY - baseY), d * .5f + .03f),
                    new Vector3(NfRange(rng, 1.2f, 2.6f), NfRange(rng, 1f, 2f), .02f), m.soot, false, null, false);
            Transform rubble = NfGroup(details, "Rubble");
            Vector3 corner = new Vector3(rng.NextDouble() < .5 ? -w * .5f : w * .5f, 0, d * .5f);
            Material[] mats = { m.debris, facade, m.concrete, m.charred };
            for (int i = 0; i < 26; i++)
            {
                bool heap = i < 16;
                float s = NfRange(rng, .25f, heap ? 1.2f : .6f);
                Vector3 p = heap
                    ? corner + new Vector3(NfRange(rng, -2.2f, 2.2f), 0, NfRange(rng, -1f, 2.2f))
                    : new Vector3(NfRange(rng, -w * .5f - 1.5f, w * .5f + 1.5f), 0, NfRange(rng, -d * .5f - 1.5f, d * .5f + 1.8f));
                p.y = s * .25f;
                NfBox(rubble, s > .7f ? "Rubble Block" : "Rubble Chunk", p, new Vector3(s, s * NfRange(rng, .35f, .9f), s * NfRange(rng, .6f, 1.3f)),
                    mats[rng.Next(mats.Length)], s > .7f, Quaternion.Euler(NfRange(rng, -25, 25), NfRange(rng, 0, 360), NfRange(rng, -25, 25)));
            }
            for (int i = 0; i < 4; i++)
                NfPrim(PrimitiveType.Cylinder, rubble, "Bent Rebar", corner + new Vector3(NfRange(rng, -1.5f, 1.5f), .5f, NfRange(rng, 0, 1.5f)),
                    new Vector3(.05f, NfRange(rng, .5f, .9f), .05f), m.rust, false, Quaternion.Euler(NfRange(rng, -50, 50), NfRange(rng, 0, 360), NfRange(rng, -50, 50)), false);
        }
    }
}
