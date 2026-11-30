using System;
using System.Collections.Generic;
using AlphaProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class BuildBasicBuildingParts
{
    private const string Folder = "Assets/Environment/BuildingParts/BasicBuilding";
    private const string ModelPath = Folder + "/basic building.fbx";
    private const string PrefabFolder = Folder + "/Prefabs";
    private const string MaterialFolder = Folder + "/Materials";
    private const string ScenePath = "Assets/Scenes/ExplorationBlockout.unity";
    private const string GaragePrefabPath = "Assets/Vehicles/Garage/HoundGarage.prefab";
    private const string BedroomPrefabFolder =
        "Assets/Low Poly Bedroom Asset Pack/Kyle Fuji/Prefabs";
    private const string HouseholdPrefabFolder =
        "Assets/JeffamazedDev/HouseholdPropsPack/Prefabs";
    private const float ImportedUnitScale = 35f;

    private struct PartDefinition
    {
        public readonly string MeshName;
        public readonly string PrefabName;

        public PartDefinition(string meshName, string prefabName)
        {
            MeshName = meshName;
            PrefabName = prefabName;
        }
    }

    private static readonly PartDefinition[] Parts =
    {
        new PartDefinition("basic_base", "Basic Base"),
        new PartDefinition("basic_roop", "Basic Roof"),
        new PartDefinition("basic_wall", "Basic Wall"),
        new PartDefinition("basic_wall_door", "Wall With Door"),
        new PartDefinition("basic_wall_window", "Wall With Window"),
        new PartDefinition("garage_door_left", "Garage Door Left"),
        new PartDefinition("garage_door_right", "Garage Door Right"),
        new PartDefinition("polySurface1", "Garage Door Frame"),
        new PartDefinition("polySurface2", "Garage Door Panel"),
        new PartDefinition("slide_door", "Sliding Door"),
        new PartDefinition("wall_armor", "Wall Armor")
    };

    [InitializeOnLoadMethod]
    private static void AttachDoorAfterReload()
    {
        EditorApplication.delayCall += () =>
        {
            EnsureSlidingDoorInWall();
            EnsurePlayerSizedBuildings();
            ResizeExistingGarageDoorWalls();
            ResizeExistingBuildingLayout();
        };
    }

    [MenuItem("Alpha Project/Buildings/Attach Sliding Door To Wall")]
    public static void EnsureSlidingDoorInWall()
    {
        string wallPath = PrefabFolder + "/Wall With Door.prefab";
        GameObject wallPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(wallPath);
        GameObject doorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            PrefabFolder + "/Sliding Door.prefab");
        if (wallPrefab == null || doorPrefab == null) return;
        if (wallPrefab.transform.Find("Sliding Door") != null
            && wallPrefab.GetComponent<SlidingDoorController>() != null) return;

        GameObject wall = PrefabUtility.LoadPrefabContents(wallPath);
        try
        {
            if (wall.transform.Find("Sliding Door") == null)
            {
                GameObject door = UnityEngine.Object.Instantiate(doorPrefab, wall.transform);
                door.name = "Sliding Door";
                door.transform.localPosition = Vector3.zero;
                door.transform.localRotation = Quaternion.identity;
                door.transform.localScale = Vector3.one;
            }
            if (wall.GetComponent<SlidingDoorController>() == null)
                wall.AddComponent<SlidingDoorController>();
            if (PrefabUtility.SaveAsPrefabAsset(wall, wallPath) == null)
                throw new InvalidOperationException("Could not attach sliding door: " + wallPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(wall);
        }
    }

    [MenuItem("Alpha Project/Buildings/Match Building Size To Player")]
    public static void EnsurePlayerSizedBuildings()
    {
        GameObject wallPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            PrefabFolder + "/Basic Wall.prefab");
        Transform wallMesh = wallPrefab != null
            ? wallPrefab.transform.Find("basic_wall") : null;
        if (wallMesh == null) return;
        float currentScale = wallMesh.localScale.y;
        float targetScale = 10f * ImportedUnitScale;
        if (currentScale >= targetScale - 0.01f) return;
        float factor = targetScale / currentScale;

        foreach (PartDefinition definition in Parts)
        {
            string path = PrefabFolder + "/" + definition.PrefabName + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) continue;
            GameObject part = PrefabUtility.LoadPrefabContents(path);
            try
            {
                foreach (MeshFilter filter in part.GetComponentsInChildren<MeshFilter>(true))
                {
                    Transform mesh = filter.transform;
                    mesh.localPosition *= factor;
                    mesh.localScale *= factor;
                }
                if (PrefabUtility.SaveAsPrefabAsset(part, path) == null)
                    throw new InvalidOperationException("Could not resize building part: " + path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(part);
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("Basic building parts resized for a 1.8 m player: door 2.1 m, wall 3.5 m.");
    }

    [MenuItem("Alpha Project/Buildings/Resize Existing Garage Door Walls")]
    public static void ResizeExistingGarageDoorWalls()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        GameObject sidePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            PrefabFolder + "/Garage Door Left.prefab");
        Transform targetMesh = sidePrefab != null
            ? sidePrefab.transform.Find("garage_door_left") : null;
        if (targetMesh == null) return;

        int resized = 0;
        foreach (Transform root in UnityEngine.Object.FindObjectsByType<Transform>())
        {
            if (root.name != "Garage Door Wall" || !root.gameObject.scene.IsValid()
                || root.gameObject.layer == 2
                || (root.hideFlags & HideFlags.HideAndDontSave) != 0) continue;
            Transform existingMesh = root.Find("Garage Door Left/garage_door_left");
            if (existingMesh == null || existingMesh.localScale.y <= 0f) continue;
            float factor = targetMesh.localScale.y / existingMesh.localScale.y;
            if (factor <= 1.01f || factor > 2f) continue;

            foreach (Transform part in root)
            {
                Undo.RecordObject(part, "Resize garage door wall");
                part.localPosition *= factor;
                foreach (MeshFilter filter in part.GetComponentsInChildren<MeshFilter>())
                {
                    Transform mesh = filter.transform;
                    Undo.RecordObject(mesh, "Resize garage door wall");
                    if (mesh != part) mesh.localPosition *= factor;
                    mesh.localScale *= factor;
                }
            }
            BuildingPlacedPart marker = root.GetComponent<BuildingPlacedPart>();
            if (marker != null)
            {
                Undo.RecordObject(marker, "Resize garage door wall");
                marker.Initialize(marker.Kind, marker.Support, marker.WallSide,
                    marker.Footprint * factor, marker.HasDoorOpening,
                    marker.SecondarySupport);
            }
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            resized++;
        }
        if (resized > 0)
        {
            SceneView.RepaintAll();
            Debug.Log("Resized garage door walls in open scenes: " + resized);
        }
    }

    [MenuItem("Alpha Project/Buildings/Match Existing Building Snaps")]
    public static void ResizeExistingBuildingLayout()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var parts = new List<BuildingPlacedPart>();
        var positions = new Dictionary<BuildingPlacedPart, Vector3>();
        var pending = new HashSet<BuildingPlacedPart>();
        foreach (BuildingPlacedPart part in UnityEngine.Object.FindObjectsByType<BuildingPlacedPart>())
        {
            if (!part.gameObject.scene.IsValid() || part.gameObject.layer == 2) continue;
            parts.Add(part);
            positions.Add(part, part.transform.position);
            if (part.Kind != BuildingPartKind.Foundation || part.Footprint.x <= 0f)
                continue;
            float scale = BuildingFootprint.Measure(part.transform).x / part.Footprint.x;
            if (scale > 1.2f && scale < 1.6f) pending.Add(part);
        }
        if (pending.Count == 0) return;

        var pivots = new Dictionary<BuildingPlacedPart, Vector2>();
        var scales = new Dictionary<BuildingPlacedPart, float>();
        while (pending.Count > 0)
        {
            BuildingPlacedPart first = null;
            foreach (BuildingPlacedPart part in pending) { first = part; break; }
            pending.Remove(first);
            var cluster = new List<BuildingPlacedPart> { first };
            for (int i = 0; i < cluster.Count; i++)
            {
                BuildingPlacedPart current = cluster[i];
                var neighbors = new List<BuildingPlacedPart>();
                foreach (BuildingPlacedPart candidate in pending)
                {
                    float distance = Vector2.Distance(
                        new Vector2(positions[current].x, positions[current].z),
                        new Vector2(positions[candidate].x, positions[candidate].z));
                    float step = Mathf.Max(current.Footprint.x, current.Footprint.y,
                        candidate.Footprint.x, candidate.Footprint.y);
                    if (distance <= step * 1.51f
                        && Mathf.Abs(positions[current].y - positions[candidate].y) < 1f)
                        neighbors.Add(candidate);
                }
                foreach (BuildingPlacedPart neighbor in neighbors)
                {
                    pending.Remove(neighbor);
                    cluster.Add(neighbor);
                }
            }
            Vector2 pivot = Vector2.zero;
            foreach (BuildingPlacedPart foundation in cluster)
                pivot += new Vector2(positions[foundation].x, positions[foundation].z);
            pivot /= cluster.Count;
            foreach (BuildingPlacedPart foundation in cluster)
            {
                pivots.Add(foundation, pivot);
                scales.Add(foundation,
                    BuildingFootprint.Measure(foundation.transform).x / foundation.Footprint.x);
            }
        }

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Resize building layout and snaps");
        int moved = 0;
        foreach (BuildingPlacedPart part in parts)
        {
            BuildingPlacedPart foundation = FindFoundation(part);
            if (foundation == null || !pivots.TryGetValue(foundation, out Vector2 pivot))
                continue;
            float factor = scales[foundation];
            Renderer foundationRenderer = foundation.GetComponentInChildren<Renderer>();
            float oldHeight = foundationRenderer != null
                ? foundationRenderer.bounds.size.y / factor : 2.5f;
            float groundY = positions[foundation].y
                + oldHeight * BuildingPlacedPart.FoundationBuriedFraction;
            Vector3 old = positions[part];
            Vector3 resized = new Vector3(
                pivot.x + (old.x - pivot.x) * factor,
                groundY + (old.y - groundY) * factor,
                pivot.y + (old.z - pivot.y) * factor);
            Undo.RecordObject(part.transform, "Resize building layout and snaps");
            part.transform.position = resized;
            PrefabUtility.RecordPrefabInstancePropertyModifications(part.transform);
            Undo.RecordObject(part, "Update building footprint");
            part.Initialize(part.Kind, part.Support, part.WallSide,
                BuildingFootprint.Measure(part.transform), part.HasDoorOpening,
                part.SecondarySupport);
            PrefabUtility.RecordPrefabInstancePropertyModifications(part);
            EditorSceneManager.MarkSceneDirty(part.gameObject.scene);
            moved++;
        }
        Undo.CollapseUndoOperations(group);
        if (moved > 0)
        {
            SceneView.RepaintAll();
            Debug.Log("Moved existing building parts to player-sized snap positions: " + moved);
        }
    }

    private static BuildingPlacedPart FindFoundation(BuildingPlacedPart part)
    {
        for (int i = 0; part != null && i < 12; i++, part = part.Support)
            if (part.Kind == BuildingPartKind.Foundation) return part;
        return null;
    }

    [MenuItem("Alpha Project/Buildings/Build Basic Building Parts")]
    public static void Build()
    {
        AssetDatabase.Refresh();
        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (source == null)
            throw new InvalidOperationException("Building FBX was not found: " + ModelPath);
        EnsureFolder(PrefabFolder);
        EnsureFolder(MaterialFolder);

        Material wall = Lit("BasicWall", new Color(0.48f, 0.47f, 0.43f));
        Material corner = Lit("Corner", new Color(0.28f, 0.29f, 0.3f));
        Material door = Lit("Door", new Color(0.22f, 0.24f, 0.26f));
        Material frame = Lit("WindowFrame", new Color(0.13f, 0.15f, 0.18f));
        Material armor = Lit("Armor", new Color(0.31f, 0.33f, 0.35f));
        HologramMaterial();

        GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(source);
        try
        {
            foreach (PartDefinition definition in Parts)
            {
                MeshRenderer sourceRenderer = FindRenderer(model, definition.MeshName);
                if (sourceRenderer == null)
                    throw new InvalidOperationException("Building mesh is missing: " + definition.MeshName);

                GameObject root = new GameObject(definition.PrefabName);
                try
                {
                    GameObject piece = UnityEngine.Object.Instantiate(sourceRenderer.gameObject);
                    piece.name = definition.MeshName;
                    piece.transform.SetParent(root.transform, false);
                    piece.transform.localPosition = Vector3.zero;
                    piece.transform.localRotation = sourceRenderer.transform.rotation;
                    piece.transform.localScale = sourceRenderer.transform.lossyScale
                        * ImportedUnitScale;

                    MeshRenderer renderer = piece.GetComponent<MeshRenderer>();
                    Material[] imported = renderer.sharedMaterials;
                    Material[] converted = new Material[Mathf.Max(1, imported.Length)];
                    for (int i = 0; i < converted.Length; i++)
                        converted[i] = MapMaterial(i < imported.Length ? imported[i] : null,
                            wall, corner, door, frame, armor);
                    renderer.sharedMaterials = converted;

                    Bounds bounds = renderer.bounds;
                    piece.transform.position -= new Vector3(bounds.center.x,
                        bounds.min.y, bounds.center.z);

                    MeshFilter filter = piece.GetComponent<MeshFilter>();
                    if (filter != null && filter.sharedMesh != null)
                    {
                        MeshCollider collider = piece.GetComponent<MeshCollider>();
                        if (collider == null) collider = piece.AddComponent<MeshCollider>();
                        collider.sharedMesh = filter.sharedMesh;
                    }

                    string path = PrefabFolder + "/" + definition.PrefabName + ".prefab";
                    if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                        throw new InvalidOperationException("Could not save building prefab: " + path);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(model);
        }

        EnsureSlidingDoorInWall();

        ResizeExistingGarageDoorWalls();
        ResizeExistingBuildingLayout();

        AssetDatabase.SaveAssets();
        Debug.Log("Basic Building parts ready: " + Parts.Length);
    }

    [MenuItem("Alpha Project/Buildings/Install Basic Building Mode")]
    public static void Install()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabFolder + "/Basic Wall.prefab") == null)
            Build();

        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        FirstPersonController controller = null;
        foreach (GameObject root in scene.GetRootGameObjects())
            if (root.name == "Player") controller = root.GetComponent<FirstPersonController>();
        if (controller == null)
            throw new InvalidOperationException("Player controller was not found in ExplorationBlockout.");

        string[] bedroomPaths = PrefabPathsIn(BedroomPrefabFolder);
        string[] householdPaths = PrefabPathsIn(HouseholdPrefabFolder);
        GameObject[] prefabs = new GameObject[Parts.Length + 1
            + bedroomPaths.Length + householdPaths.Length];
        for (int i = 0; i < Parts.Length; i++)
        {
            string path = PrefabFolder + "/" + Parts[i].PrefabName + ".prefab";
            prefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefabs[i] == null)
                throw new InvalidOperationException("Building part prefab was not found: " + path);
        }
        prefabs[Parts.Length] = AssetDatabase.LoadAssetAtPath<GameObject>(GaragePrefabPath);
        if (prefabs[Parts.Length] == null)
            throw new InvalidOperationException("Garage prefab was not found: " + GaragePrefabPath);
        for (int i = 0; i < bedroomPaths.Length; i++)
            prefabs[Parts.Length + 1 + i] = LoadFurniturePrefab(bedroomPaths[i]);
        for (int i = 0; i < householdPaths.Length; i++)
            prefabs[Parts.Length + 1 + bedroomPaths.Length + i] =
                LoadFurniturePrefab(householdPaths[i]);

        BasicBuildingMode mode = controller.GetComponent<BasicBuildingMode>();
        if (mode == null) mode = controller.gameObject.AddComponent<BasicBuildingMode>();
        mode.Configure(controller.GetComponentInChildren<Camera>(true), controller,
            controller.GetComponent<PrototypeWeapon>(), prefabs, HologramMaterial(),
            Parts.Length + 1, bedroomPaths.Length);
        EditorUtility.SetDirty(mode);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("Building mode installed with " + prefabs.Length +
            " parts (" + bedroomPaths.Length + " bedroom, " + householdPaths.Length +
            " household). B toggles construction.");
    }

    private static string[] PrefabPathsIn(string folder)
    {
        var paths = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                paths.Add(path);
        }
        paths.Sort(StringComparer.Ordinal);
        return paths.ToArray();
    }

    private static GameObject LoadFurniturePrefab(string path)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            throw new InvalidOperationException("Furniture prefab was not found: " + path);
        return prefab;
    }

    [MenuItem("Alpha Project/Buildings/Set Up Basic Building")]
    public static void SetUp()
    {
        Build();
        Install();
    }

    private static MeshRenderer FindRenderer(GameObject model, string name)
    {
        foreach (MeshRenderer renderer in model.GetComponentsInChildren<MeshRenderer>(true))
            if (renderer.name == name) return renderer;
        return null;
    }

    private static Material MapMaterial(Material imported, Material wall,
        Material corner, Material door, Material frame, Material armor)
    {
        if (imported == null) return wall;
        string name = imported.name.ToLowerInvariant();
        if (name.Contains("corner")) return corner;
        if (name.Contains("window") || name.Contains("frame")) return frame;
        if (name.Contains("door")) return door;
        if (name.Contains("openpbr")) return armor;
        return wall;
    }

    private static Material Lit(string name, Color color)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                throw new InvalidOperationException("URP/Lit shader was not found.");
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", 0.25f);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material HologramMaterial()
    {
        EnsureFolder(MaterialFolder);
        string path = MaterialFolder + "/BuildingHologram.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        Shader shader = Shader.Find("Alpha Project/Building Hologram");
        if (shader == null)
            throw new InvalidOperationException("Building hologram shader was not found.");
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.shader = shader;
        material.SetColor("_BaseColor", new Color(0.15f, 0.95f, 0.35f, 0.45f));
        EditorUtility.SetDirty(material);
        return material;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = path.Substring(0, path.LastIndexOf('/'));
        string name = path.Substring(path.LastIndexOf('/') + 1);
        AssetDatabase.CreateFolder(parent, name);
    }
}
