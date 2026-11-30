using System.Collections.Generic;
using AlphaProject;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class BuildingSceneBuilder : EditorWindow
{
    private const string PrefabFolder = "Assets/Environment/BuildingParts/BasicBuilding/Prefabs/";
    private const string HologramPath = "Assets/Environment/BuildingParts/BasicBuilding/Materials/BuildingHologram.mat";

    private static readonly string[] PartNames =
    {
        "Basic Base", "Basic Roof", "Basic Wall", "Wall With Door",
        "Wall With Window", "Garage Door", "Wall Armor"
    };

    private sealed class ScenePart
    {
        public GameObject Root;
        public BuildingPlacedPart Marker;
        public BuildingPartKind Kind;
        public ScenePart Support;
        public ScenePart SecondarySupport;
        public int Side = -1;
        public Vector2 Footprint;
        public bool HasDoorOpening;

        public ScenePart Foundation => Kind == BuildingPartKind.Foundation ? this
            : Kind == BuildingPartKind.Wall || Kind == BuildingPartKind.Roof
                || Kind == BuildingPartKind.GarageDoor ? Support
            : Kind == BuildingPartKind.Door && Support != null ? Support.Foundation : null;
    }

    private readonly List<ScenePart> sceneParts = new List<ScenePart>();
    private readonly Dictionary<GameObject, ScenePart> partsByRoot =
        new Dictionary<GameObject, ScenePart>();
    private readonly GameObject[] prefabs = new GameObject[PartNames.Length];

    private GameObject preview;
    private Material previewMaterial;
    private int selectedIndex;
    private int rotationSteps;
    private float initialYaw;
    private bool placing;
    private bool registryDirty = true;
    private double lastRegistryRefresh;
    private bool validPlacement;
    private Vector3 placementPosition;
    private Quaternion placementRotation;
    private ScenePart placementSupport;
    private ScenePart placementSecondSupport;
    private ScenePart garageFirstWall;
    private ScenePart garageSecondWall;
    private int placementSide = -1;
    private ScenePart aimedPart;
    private Scene placementScene;
    private string placementStatus = "Choose a part to begin";
    private Vector3 previewSize;
    private Vector2 paletteScroll;

    [MenuItem("Alpha Project/Buildings/Scene Builder")]
    public static void Open()
    {
        GetWindow<BuildingSceneBuilder>("Scene Builder").Show();
    }

    [MenuItem("Alpha Project/Buildings/Align Existing Garage Doors")]
    public static void AlignExistingGarageDoors()
    {
        int changed = 0;
        foreach (BuildingPlacedPart part in FindObjectsByType<BuildingPlacedPart>())
        {
            if (part.Kind != BuildingPartKind.GarageDoor) continue;
            Transform left = part.transform.Find("Garage Door Left");
            Transform right = part.transform.Find("Garage Door Right");
            Transform frame = part.transform.Find("Garage Door Frame");
            Transform panel = part.transform.Find("Garage Door Panel");
            if (left == null || right == null || frame == null || panel == null)
                continue;
            Undo.RecordObjects(new UnityEngine.Object[] { left, right, frame, panel },
                "Align garage door");
            bool wallsChanged = GarageDoorAssembly.AlignSideWalls(part.gameObject);
            bool frameChanged = GarageDoorAssembly.AlignFrame(part.gameObject);
            bool panelChanged = GarageDoorAssembly.AlignPanel(part.gameObject);
            if (!wallsChanged && !frameChanged && !panelChanged) continue;
            if (wallsChanged)
            {
                EditorUtility.SetDirty(left);
                EditorUtility.SetDirty(right);
            }
            if (frameChanged) EditorUtility.SetDirty(frame);
            if (panelChanged) EditorUtility.SetDirty(panel);
            changed++;
        }
        if (changed > 0) SceneView.RepaintAll();
        Debug.Log("Aligned garage door walls, frames and panels: " + changed);
    }

    private void OnEnable()
    {
        LoadPrefabs();
        SceneView.duringSceneGui += OnSceneGUI;
        EditorApplication.hierarchyChanged += MarkRegistryDirty;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        Undo.undoRedoPerformed += MarkRegistryDirty;
    }

    private void OnDisable()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        EditorApplication.hierarchyChanged -= MarkRegistryDirty;
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        Undo.undoRedoPerformed -= MarkRegistryDirty;
        DestroyPreview();
    }

    private void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode) StopPlacing();
    }

    private void LoadPrefabs()
    {
        for (int i = 0; i < PartNames.Length; i++)
            prefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(
                PrefabFolder + (PartNames[i] == "Garage Door"
                    ? "Garage Door Left" : PartNames[i]) + ".prefab");
    }

    private void OnGUI()
    {
        GUILayout.Label("Scene building", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Choose a part, then place it in the Scene view. Existing Basic Building prefabs are usable as anchors.",
            MessageType.Info);
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorGUILayout.HelpBox("Stop Play mode to edit the scene.", MessageType.Warning);
            return;
        }

        if (GUILayout.Button(placing ? "Stop placing (Esc)" : "Start placing selected part",
            GUILayout.Height(34f)))
        {
            if (placing) StopPlacing();
            else SelectPart(selectedIndex);
        }

        GUILayout.Space(8f);
        paletteScroll = EditorGUILayout.BeginScrollView(paletteScroll);
        for (int i = 0; i < PartNames.Length; i++)
        {
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = i == selectedIndex
                ? new Color(0.55f, 0.85f, 0.6f) : Color.white;
            using (new EditorGUI.DisabledScope(prefabs[i] == null))
                if (GUILayout.Button(PartNames[i], GUILayout.Height(29f))) SelectPart(i);
            GUI.backgroundColor = old;
        }

        if (prefabs[selectedIndex] == null)
            EditorGUILayout.HelpBox("Building prefabs are missing. Run Alpha Project > Buildings > Build Basic Building Parts.",
                MessageType.Warning);
        GUILayout.Space(8f);
        EditorGUILayout.HelpBox(
            "Scene view: Left click = build, Q / E = rotate 15 degrees, Shift + Right click = demolish, Esc = stop. Ctrl + Z undoes edits. Snapped walls, doors, and roofs keep their alignment.",
            MessageType.None);
        GUILayout.Label(placementStatus, EditorStyles.wordWrappedLabel);
        EditorGUILayout.EndScrollView();
    }

    private void SelectPart(int index)
    {
        if (prefabs[index] == null) LoadPrefabs();
        if (prefabs[index] == null) return;
        selectedIndex = index;
        rotationSteps = 0;
        SceneView view = SceneView.lastActiveSceneView;
        initialYaw = view != null && view.camera != null
            ? Mathf.Round(view.camera.transform.eulerAngles.y / 90f) * 90f : 0f;
        placing = true;
        CreatePreview();
        MarkRegistryDirty();
        SceneView.RepaintAll();
        Repaint();
    }

    private void StopPlacing()
    {
        placing = false;
        validPlacement = false;
        placementStatus = "Choose a part to begin";
        DestroyPreview();
        SceneView.RepaintAll();
        Repaint();
    }

    private void CreatePreview()
    {
        DestroyPreview();
        preview = PartNames[selectedIndex] == "Garage Door"
            ? CreateGarageAssembly() : Instantiate(prefabs[selectedIndex]);
        if (preview == null) return;
        preview.name = PartNames[selectedIndex] + " Scene Preview";
        previewSize = WorldBounds(preview).size;
        preview.hideFlags = HideFlags.HideAndDontSave;
        SetLayer(preview.transform, 2);
        foreach (Collider collider in preview.GetComponentsInChildren<Collider>())
            collider.enabled = false;
        Material source = AssetDatabase.LoadAssetAtPath<Material>(HologramPath);
        Shader shader = source != null ? source.shader : Shader.Find("Universal Render Pipeline/Unlit");
        previewMaterial = source != null ? new Material(source) : new Material(shader);
        previewMaterial.hideFlags = HideFlags.HideAndDontSave;
        foreach (Renderer renderer in preview.GetComponentsInChildren<Renderer>())
        {
            Material[] materials = new Material[renderer.sharedMaterials.Length];
            for (int i = 0; i < materials.Length; i++) materials[i] = previewMaterial;
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    private void DestroyPreview()
    {
        if (preview != null) DestroyImmediate(preview);
        if (previewMaterial != null) DestroyImmediate(previewMaterial);
        preview = null;
        previewMaterial = null;
    }

    private static void SetLayer(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        foreach (Transform child in root) SetLayer(child, layer);
    }

    private void OnSceneGUI(SceneView view)
    {
        if (!placing || preview == null || EditorApplication.isPlayingOrWillChangePlaymode)
            return;
        Event current = Event.current;
        if (current.type == EventType.Layout)
            HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

        if (current.type == EventType.KeyDown)
        {
            if (current.keyCode == KeyCode.Escape)
            {
                StopPlacing();
                current.Use();
                return;
            }
            if (current.keyCode == KeyCode.Q || current.keyCode == KeyCode.E)
            {
                rotationSteps = (rotationSteps + (current.keyCode == KeyCode.Q ? 23 : 1)) % 24;
                current.Use();
                view.Repaint();
            }
        }

        if (current.type != EventType.Repaint && current.type != EventType.MouseMove
            && current.type != EventType.MouseDrag && current.type != EventType.MouseDown
            && current.type != EventType.KeyDown) return;
        RefreshSceneParts();
        EvaluatePlacement(HandleUtility.GUIPointToWorldRay(current.mousePosition));
        if (current.type == EventType.MouseDown && !current.alt)
        {
            if (new Rect(12f, 12f, 480f, 55f).Contains(current.mousePosition))
            {
                current.Use();
                return;
            }
            if (current.button == 0)
            {
                if (validPlacement) PlacePart();
                current.Use();
            }
            else if (current.button == 1 && current.shift)
            {
                if (aimedPart != null) DemolishPart(aimedPart);
                current.Use();
            }
        }
        Handles.BeginGUI();
        GUI.Box(new Rect(12f, 12f, 480f, 55f),
            PartNames[selectedIndex] + "  |  " + placementStatus);
        Handles.EndGUI();
    }

    private void EvaluatePlacement(Ray ray)
    {
        validPlacement = false;
        placementSupport = null;
        placementSecondSupport = null;
        garageFirstWall = null;
        garageSecondWall = null;
        placementSide = -1;
        aimedPart = null;
        placementScene = SceneManager.GetActiveScene();
        placementStatus = "Aim at a valid surface";
        placementRotation = Quaternion.Euler(0f, initialYaw + rotationSteps * 15f, 0f);
        placementPosition = ray.GetPoint(8f);
        Physics.SyncTransforms();
        if (Physics.Raycast(ray, out RaycastHit hit, 10000f,
            ~(1 << 2), QueryTriggerInteraction.Ignore))
        {
            placementScene = hit.collider.gameObject.scene;
            placementPosition = hit.point;
            aimedPart = FindPartAt(hit.collider.transform);
            switch (GetKind(PartNames[selectedIndex]))
            {
                case BuildingPartKind.Foundation: validPlacement = PlaceFoundation(hit); break;
                case BuildingPartKind.Wall: validPlacement = PlaceWall(hit); break;
                case BuildingPartKind.Roof: validPlacement = PlaceRoof(hit); break;
                case BuildingPartKind.Door: validPlacement = PlaceDoor(); break;
                case BuildingPartKind.Armor: validPlacement = PlaceArmor(hit); break;
                case BuildingPartKind.GarageDoor: validPlacement = PlaceGarageDoor(hit); break;
                default:
                    validPlacement = true;
                    placementStatus = "Free placement";
                    break;
            }
        }
        preview.transform.SetPositionAndRotation(placementPosition, placementRotation);
        previewMaterial.SetColor("_BaseColor", validPlacement
            ? new Color(0.15f, 0.95f, 0.35f, 0.45f)
            : new Color(0.95f, 0.2f, 0.15f, 0.45f));
        Repaint();
    }

    private bool PlaceFoundation(RaycastHit hit)
    {
        ScenePart anchor = aimedPart?.Foundation;
        if (anchor == null && !(hit.collider is TerrainCollider))
        {
            placementStatus = "Foundation: terrain only";
            return false;
        }
        if (anchor != null)
        {
            placementPosition = AdjacentPosition(anchor, ClosestSide(anchor, hit.point));
            placementRotation = anchor.Root.transform.rotation;
        }
        else if (!FindNearbyFoundation(hit.point, out anchor, out placementPosition,
            out placementRotation))
            placementPosition = new Vector3(Mathf.Round(hit.point.x * 2f) * 0.5f,
                hit.point.y, Mathf.Round(hit.point.z * 2f) * 0.5f);
        if (anchor != null)
        {
            placementPosition.y = WorldBounds(anchor.Root).max.y - previewSize.y;
        }
        else
        {
            if (!TryTerrainFootprint(placementPosition, placementRotation, previewSize,
                out float height))
            {
                placementStatus = "Foundation: level terrain required";
                return false;
            }
            placementPosition.y = height - previewSize.y * BuildingPlacedPart.FoundationBuriedFraction;
        }
        foreach (ScenePart part in sceneParts)
            if (part.Kind == BuildingPartKind.Foundation
                && FootprintsOverlap(placementPosition, placementRotation,
                    new Vector2(previewSize.x, previewSize.z), part.Root.transform.position,
                    part.Root.transform.rotation, part.Footprint))
            {
                placementStatus = "Foundation: space is occupied";
                return false;
            }
        placementStatus = anchor == null ? "Foundation: place on terrain"
            : "Foundation: snapped to adjacent foundation";
        return true;
    }

    private bool PlaceWall(RaycastHit hit)
    {
        ScenePart foundation = aimedPart?.Foundation;
        if (foundation == null)
        {
            placementStatus = "Wall: aim at a foundation edge";
            return false;
        }
        int side = ClosestSide(foundation, hit.point);
        Vector3 direction = SideVector(side);
        placementPosition = foundation.Root.transform.position
            + foundation.Root.transform.rotation * new Vector3(
                direction.x * foundation.Footprint.x * 0.5f, 0f,
                direction.z * foundation.Footprint.y * 0.5f);
        placementPosition.y = WorldBounds(foundation.Root).max.y;
        placementRotation = foundation.Root.transform.rotation
            * Quaternion.Euler(0f, SideYaw(side), 0f);
        if (FindPart(BuildingPartKind.Wall, foundation, side) != null)
        {
            placementStatus = "Wall slot is occupied";
            return false;
        }
        placementSupport = foundation;
        placementSide = side;
        placementStatus = "Wall: snapped to foundation edge";
        return true;
    }

    private bool PlaceRoof(RaycastHit hit)
    {
        if (aimedPart != null && aimedPart.Kind == BuildingPartKind.Roof)
        {
            ScenePart source = aimedPart.Foundation;
            if (source == null) return false;
            Vector3 expected = AdjacentPosition(source,
                ClosestSide(source, hit.point));
            foreach (ScenePart part in sceneParts)
            {
                if (part.Kind != BuildingPartKind.Foundation
                    || PlanarDistance(part.Root.transform.position, expected) > 0.25f)
                    continue;
                if (FindPart(BuildingPartKind.Roof, part, -1) != null) break;
                placementPosition = part.Root.transform.position;
                placementPosition.y = aimedPart.Root.transform.position.y;
                placementRotation = aimedPart.Root.transform.rotation;
                placementSupport = part;
                placementStatus = "Roof: snapped beside roof";
                return true;
            }
            placementStatus = "Roof: adjacent empty foundation required";
            return false;
        }
        ScenePart wall = aimedPart != null && aimedPart.Kind == BuildingPartKind.Door
            ? aimedPart.Support : aimedPart;
        if (wall == null || (wall.Kind != BuildingPartKind.Wall
            && wall.Kind != BuildingPartKind.GarageDoor) || wall.Foundation == null)
        {
            placementStatus = "Roof: aim at a built wall";
            return false;
        }
        ScenePart foundation = wall.Foundation;
        if (wall.Kind == BuildingPartKind.GarageDoor
            && wall.SecondarySupport != null
            && Vector3.Distance(hit.point, wall.SecondarySupport.Root.transform.position)
                < Vector3.Distance(hit.point, foundation.Root.transform.position))
            foundation = wall.SecondarySupport;
        placementPosition = foundation.Root.transform.position;
        placementPosition.y = wall.Kind == BuildingPartKind.GarageDoor
            ? GarageDoorAssembly.StructuralTop(wall.Root)
            : WorldBounds(wall.Root).max.y;
        placementRotation = foundation.Root.transform.rotation;
        if (FindPart(BuildingPartKind.Roof, foundation, -1) != null)
        {
            placementStatus = "Roof is already installed here";
            return false;
        }
        placementSupport = foundation;
        placementStatus = "Roof: snapped above wall";
        return true;
    }

    private bool PlaceDoor()
    {
        if (aimedPart == null || aimedPart.Kind != BuildingPartKind.Wall
            || !aimedPart.HasDoorOpening)
        {
            placementStatus = "Sliding door: aim at a wall with door opening";
            return false;
        }
        if (FindPart(BuildingPartKind.Door, aimedPart, -1) != null)
        {
            placementStatus = "Door opening is occupied";
            return false;
        }
        if (aimedPart.Root.transform.Find("Sliding Door") != null)
        {
            placementStatus = "Door opening is occupied";
            return false;
        }
        placementPosition = aimedPart.Root.transform.position;
        placementRotation = aimedPart.Root.transform.rotation;
        placementSupport = aimedPart;
        placementStatus = "Sliding door: snapped into opening";
        return true;
    }

    private bool PlaceArmor(RaycastHit hit)
    {
        if (aimedPart == null || aimedPart.Kind != BuildingPartKind.Wall)
        {
            placementStatus = "Wall Armor: aim at a wall face";
            return false;
        }
        Transform wall = aimedPart.Root.transform;
        Vector3 normal = Quaternion.Inverse(wall.rotation) * hit.normal;
        if (Mathf.Abs(normal.x) < 0.5f || aimedPart.Footprint.y < previewSize.z)
        {
            placementStatus = "Wall Armor: aim at a flat wall face";
            return false;
        }
        float face = Mathf.Sign(normal.x);
        Vector3 localHit = Quaternion.Inverse(wall.rotation)
            * (hit.point - wall.position);
        float z = Mathf.Clamp(localHit.z,
            -(aimedPart.Footprint.y - previewSize.z) * 0.5f,
            (aimedPart.Footprint.y - previewSize.z) * 0.5f);
        float x = face * (aimedPart.Footprint.x + previewSize.x) * 0.5f;
        placementPosition = wall.position + wall.rotation * new Vector3(x, 0f, z);
        Bounds bounds = WorldBounds(aimedPart.Root);
        placementPosition.y = Mathf.Clamp(hit.point.y - previewSize.y * 0.5f,
            bounds.min.y, bounds.max.y - previewSize.y);
        placementRotation = wall.rotation
            * Quaternion.Euler(0f, face > 0f ? 0f : 180f, 0f);
        foreach (ScenePart part in sceneParts)
        {
            if (part.Kind != BuildingPartKind.Armor || part.Support != aimedPart)
                continue;
            Vector3 delta = Quaternion.Inverse(wall.rotation)
                * (part.Root.transform.position - placementPosition);
            if (Mathf.Abs(delta.x) < previewSize.x
                && Mathf.Abs(delta.z) < previewSize.z
                && Mathf.Abs(delta.y) < previewSize.y)
            {
                placementStatus = "Wall Armor: space is occupied";
                return false;
            }
        }
        placementSupport = aimedPart;
        placementStatus = "Wall Armor: attached to wall";
        return true;
    }

    private bool PlaceGarageDoor(RaycastHit hit)
    {
        if (!IsBasicWall(aimedPart) || aimedPart.Foundation == null)
        {
            placementStatus = "Garage Door: aim at a Basic Wall";
            return false;
        }
        ScenePart neighbor = null;
        float best = float.MaxValue;
        Transform wall = aimedPart.Root.transform;
        Vector3 aim = Quaternion.Inverse(wall.rotation) * (hit.point - wall.position);
        foreach (ScenePart part in sceneParts)
        {
            if (part == aimedPart || !IsBasicWall(part) || part.Foundation == null
                || part.Foundation == aimedPart.Foundation || part.Side != aimedPart.Side
                || Quaternion.Angle(part.Root.transform.rotation, wall.rotation) > 1f)
                continue;
            Vector3 delta = Quaternion.Inverse(wall.rotation)
                * (part.Root.transform.position - wall.position);
            float width = aimedPart.Footprint.y;
            if (Mathf.Abs(delta.x) > 0.25f || Mathf.Abs(delta.y) > 0.2f
                || Mathf.Abs(Mathf.Abs(delta.z) - width) > 0.25f) continue;
            float score = Mathf.Abs(Mathf.Abs(delta.z) - width)
                + (Mathf.Sign(delta.z) == Mathf.Sign(aim.z) ? 0f : 1f);
            if (score >= best) continue;
            best = score;
            neighbor = part;
        }
        if (neighbor == null)
        {
            placementStatus = "Garage Door: two adjacent Basic Walls required";
            return false;
        }
        Vector3 offset = Quaternion.Inverse(wall.rotation)
            * (neighbor.Root.transform.position - wall.position);
        garageFirstWall = offset.z > 0f ? aimedPart : neighbor;
        garageSecondWall = offset.z > 0f ? neighbor : aimedPart;
        placementSupport = garageFirstWall.Foundation;
        placementSecondSupport = garageSecondWall.Foundation;
        placementSide = garageFirstWall.Side;
        placementPosition = (garageFirstWall.Root.transform.position
            + garageSecondWall.Root.transform.position) * 0.5f;
        placementRotation = garageFirstWall.Root.transform.rotation
            * Quaternion.Euler(0f, 180f, 0f);
        placementStatus = "Garage Door: replaces two Basic Walls";
        return true;
    }

    private static bool IsBasicWall(ScenePart part)
    {
        return part != null && part.Kind == BuildingPartKind.Wall
            && part.Root.transform.Find("basic_wall") != null;
    }

    private GameObject CreateGarageAssembly()
    {
        GameObject wall = LoadPart("Basic Wall");
        if (wall == null) return null;
        return GarageDoorAssembly.Create(LoadPart("Garage Door Left"),
            LoadPart("Garage Door Right"), LoadPart("Garage Door Frame"),
            LoadPart("Garage Door Panel"), OrientedFootprint(wall.transform).y);
    }

    private static GameObject LoadPart(string name)
    {
        return AssetDatabase.LoadAssetAtPath<GameObject>(
            PrefabFolder + name + ".prefab");
    }

    private void PlacePart()
    {
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Build " + PartNames[selectedIndex]);
        Scene scene = placementSupport != null
            ? placementSupport.Root.scene : placementScene.IsValid()
                ? placementScene : SceneManager.GetActiveScene();
        if (PartNames[selectedIndex] == "Garage Door")
        {
            BuildGarageDoor(scene, group);
            return;
        }
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[selectedIndex], scene);
        instance.transform.SetPositionAndRotation(placementPosition, placementRotation);
        Undo.RegisterCreatedObjectUndo(instance, "Build " + PartNames[selectedIndex]);
        BuildingPlacedPart support = placementSupport != null
            ? EnsureMarker(placementSupport) : null;
        BuildingPlacedPart marker = instance.GetComponent<BuildingPlacedPart>();
        if (marker == null) marker = Undo.AddComponent<BuildingPlacedPart>(instance);
        Undo.RecordObject(marker, "Set building attachment");
        marker.Initialize(GetKind(PartNames[selectedIndex]), support, placementSide,
            new Vector2(previewSize.x, previewSize.z), PartNames[selectedIndex] == "Wall With Door");
        Undo.CollapseUndoOperations(group);
        Selection.activeGameObject = instance;
        MarkRegistryDirty();
        RefreshSceneParts();
        SceneView.RepaintAll();
    }

    private void BuildGarageDoor(Scene scene, int group)
    {
        if (garageFirstWall == null || garageSecondWall == null) return;
        GameObject instance = CreateGarageAssembly();
        if (instance == null) return;
        SceneManager.MoveGameObjectToScene(instance, scene);
        instance.transform.SetPositionAndRotation(placementPosition, placementRotation);
        Undo.RegisterCreatedObjectUndo(instance, "Build Garage Door Wall");
        BuildingPlacedPart first = EnsureMarker(placementSupport);
        BuildingPlacedPart second = EnsureMarker(placementSecondSupport);
        BuildingPlacedPart marker = Undo.AddComponent<BuildingPlacedPart>(instance);
        Undo.RecordObject(marker, "Set garage door attachment");
        marker.Initialize(BuildingPartKind.GarageDoor, first, placementSide,
            new Vector2(previewSize.x, previewSize.z), false, second);

        HashSet<ScenePart> removed = new HashSet<ScenePart>
        {
            garageFirstWall, garageSecondWall
        };
        IncludeSupported(removed);
        foreach (ScenePart part in removed) Undo.DestroyObjectImmediate(part.Root);
        Undo.CollapseUndoOperations(group);
        Selection.activeGameObject = instance;
        MarkRegistryDirty();
        RefreshSceneParts();
        SceneView.RepaintAll();
    }

    private BuildingPlacedPart EnsureMarker(ScenePart part)
    {
        BuildingPlacedPart support = part.Support != null ? EnsureMarker(part.Support) : null;
        if (part.Marker == null)
            part.Marker = Undo.AddComponent<BuildingPlacedPart>(part.Root);
        Undo.RecordObject(part.Marker, "Register building attachment");
        BuildingPlacedPart secondSupport = part.SecondarySupport != null
            ? EnsureMarker(part.SecondarySupport) : null;
        part.Marker.Initialize(part.Kind, support, part.Side, part.Footprint,
            part.HasDoorOpening, secondSupport);
        return part.Marker;
    }

    private void DemolishPart(ScenePart target)
    {
        HashSet<ScenePart> removed = new HashSet<ScenePart> { target };
        IncludeSupported(removed);
        HashSet<ScenePart> affectedFoundations = new HashSet<ScenePart>();
        foreach (ScenePart part in removed)
        {
            if (part.Kind == BuildingPartKind.Wall && part.Foundation != null)
                affectedFoundations.Add(part.Foundation);
            if (part.Kind == BuildingPartKind.GarageDoor)
            {
                if (part.Support != null) affectedFoundations.Add(part.Support);
                if (part.SecondarySupport != null)
                    affectedFoundations.Add(part.SecondarySupport);
            }
        }
        foreach (ScenePart foundation in affectedFoundations)
        {
            bool hasOtherWall = false;
            foreach (ScenePart part in sceneParts)
                if ((part.Kind == BuildingPartKind.Wall
                        || part.Kind == BuildingPartKind.GarageDoor)
                    && (part.Support == foundation
                        || part.SecondarySupport == foundation)
                    && !removed.Contains(part)) hasOtherWall = true;
            if (!hasOtherWall)
                foreach (ScenePart part in sceneParts)
                    if (part.Kind == BuildingPartKind.Roof
                        && part.Support == foundation) removed.Add(part);
        }
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Demolish building part");
        foreach (ScenePart part in removed) Undo.DestroyObjectImmediate(part.Root);
        Undo.CollapseUndoOperations(group);
        MarkRegistryDirty();
        RefreshSceneParts();
        SceneView.RepaintAll();
    }

    private void IncludeSupported(HashSet<ScenePart> removed)
    {
        bool added;
        do
        {
            added = false;
            foreach (ScenePart part in sceneParts)
                if ((part.Support != null && removed.Contains(part.Support)
                    || part.SecondarySupport != null
                    && removed.Contains(part.SecondarySupport))
                    && removed.Add(part)) added = true;
        } while (added);
    }

    private ScenePart FindPart(BuildingPartKind kind, ScenePart support, int side)
    {
        foreach (ScenePart part in sceneParts)
            if ((part.Kind == kind || kind == BuildingPartKind.Wall
                    && part.Kind == BuildingPartKind.GarageDoor)
                && (part.Support == support || kind == BuildingPartKind.Wall
                    && part.SecondarySupport == support)
                && (side < 0 || part.Side == side)) return part;
        return null;
    }

    private ScenePart FindPartAt(Transform transform)
    {
        for (Transform current = transform; current != null; current = current.parent)
            if (partsByRoot.TryGetValue(current.gameObject, out ScenePart part)) return part;
        return null;
    }

    private void MarkRegistryDirty()
    {
        registryDirty = true;
        Repaint();
    }

    private void RefreshSceneParts()
    {
        if (!registryDirty && EditorApplication.timeSinceStartup - lastRegistryRefresh < 0.5)
            return;
        registryDirty = false;
        lastRegistryRefresh = EditorApplication.timeSinceStartup;
        sceneParts.Clear();
        partsByRoot.Clear();
        foreach (BuildingPlacedPart marker in FindObjectsByType<BuildingPlacedPart>())
        {
            GameObject root = marker.gameObject;
            if (root.layer == 2 || (root.hideFlags & HideFlags.HideAndDontSave) != 0)
                continue;
            ScenePart part = new ScenePart
            {
                Root = root,
                Marker = marker,
                Kind = marker.Kind,
                Side = marker.WallSide,
                Footprint = OrientedFootprint(root.transform),
                HasDoorOpening = marker.HasDoorOpening
            };
            sceneParts.Add(part);
            partsByRoot.Add(root, part);
        }
        foreach (MeshRenderer renderer in FindObjectsByType<MeshRenderer>())
        {
            Transform root = renderer.transform.parent;
            if (root == null || root.gameObject.layer == 2
                || (root.hideFlags & HideFlags.HideAndDontSave) != 0) continue;
            if (root.name == "Sliding Door" && root.parent != null
                && root.parent.Find("basic_wall_door") != null) continue;
            if (root.GetComponentInParent<BuildingPlacedPart>() != null) continue;
            if (!TryGetMeshKind(renderer.gameObject.name, root.name,
                out BuildingPartKind kind, out bool doorOpening)) continue;
            bool assembledWall = renderer.gameObject.name == "basic_wall_door"
                && root.Find("Sliding Door/slide_door") != null;
            if (!assembledWall
                && root.GetComponentsInChildren<MeshRenderer>().Length != 1) continue;
            if (partsByRoot.ContainsKey(root.gameObject)) continue;
            BuildingPlacedPart marker = root.GetComponent<BuildingPlacedPart>();
            ScenePart part = new ScenePart
            {
                Root = root.gameObject,
                Marker = marker,
                Kind = marker != null ? marker.Kind : kind,
                Side = marker != null ? marker.WallSide : -1,
                Footprint = OrientedFootprint(root),
                HasDoorOpening = marker != null ? marker.HasDoorOpening : doorOpening
            };
            sceneParts.Add(part);
            partsByRoot.Add(part.Root, part);
        }
        foreach (ScenePart part in sceneParts)
            if (part.Marker != null && part.Marker.Support != null
                && partsByRoot.TryGetValue(part.Marker.Support.gameObject,
                    out ScenePart support)) part.Support = support;
        foreach (ScenePart part in sceneParts)
            if (part.Marker != null && part.Marker.SecondarySupport != null
                && partsByRoot.TryGetValue(part.Marker.SecondarySupport.gameObject,
                    out ScenePart secondSupport)) part.SecondarySupport = secondSupport;
        foreach (ScenePart part in sceneParts)
            if (part.Kind == BuildingPartKind.Wall && part.Support == null) LinkWall(part);
        foreach (ScenePart part in sceneParts)
            if (part.Kind == BuildingPartKind.Roof && part.Support == null) LinkRoof(part);
        foreach (ScenePart part in sceneParts)
            if (part.Kind == BuildingPartKind.Door && part.Support == null) LinkDoor(part);
        foreach (ScenePart part in sceneParts)
            if (part.Kind == BuildingPartKind.Armor && part.Support == null) LinkArmor(part);
        Physics.SyncTransforms();
    }

    private void LinkWall(ScenePart wall)
    {
        ScenePart best = null;
        int bestSide = -1;
        float bestScore = float.MaxValue;
        foreach (ScenePart foundation in sceneParts)
        {
            if (foundation.Kind != BuildingPartKind.Foundation) continue;
            float vertical = Mathf.Abs(wall.Root.transform.position.y
                - WorldBounds(foundation.Root).max.y);
            if (vertical > 0.6f) continue;
            for (int side = 0; side < 4; side++)
            {
                Vector3 direction = SideVector(side);
                Vector3 expected = foundation.Root.transform.position
                    + foundation.Root.transform.rotation * new Vector3(
                        direction.x * foundation.Footprint.x * 0.5f, 0f,
                        direction.z * foundation.Footprint.y * 0.5f);
                float distance = PlanarDistance(wall.Root.transform.position, expected);
                float tolerance = Mathf.Max(0.6f,
                    Mathf.Min(foundation.Footprint.x, foundation.Footprint.y) * 0.2f);
                if (distance > tolerance || distance + vertical >= bestScore) continue;
                best = foundation;
                bestSide = side;
                bestScore = distance + vertical;
            }
        }
        wall.Support = best;
        wall.Side = bestSide;
    }

    private void LinkRoof(ScenePart roof)
    {
        float bestScore = float.MaxValue;
        foreach (ScenePart wall in sceneParts)
        {
            if ((wall.Kind != BuildingPartKind.Wall
                && wall.Kind != BuildingPartKind.GarageDoor)
                || wall.Foundation == null) continue;
            for (int slot = 0; slot < 2; slot++)
            {
                ScenePart foundation = slot == 0
                    ? wall.Foundation : wall.SecondarySupport;
                if (foundation == null) continue;
                float distance = PlanarDistance(roof.Root.transform.position,
                    foundation.Root.transform.position);
                float vertical = Mathf.Abs(roof.Root.transform.position.y
                    - WorldBounds(wall.Root).max.y);
                float tolerance = Mathf.Max(0.6f,
                    Mathf.Min(foundation.Footprint.x, foundation.Footprint.y) * 0.2f);
                if (distance > tolerance || vertical > 0.6f
                    || distance + vertical >= bestScore) continue;
                bestScore = distance + vertical;
                roof.Support = foundation;
            }
        }
    }

    private void LinkDoor(ScenePart door)
    {
        float bestDistance = float.MaxValue;
        foreach (ScenePart wall in sceneParts)
        {
            if (wall.Kind != BuildingPartKind.Wall || !wall.HasDoorOpening) continue;
            float distance = Vector3.Distance(door.Root.transform.position,
                wall.Root.transform.position);
            if (distance > 0.6f || distance >= bestDistance) continue;
            bestDistance = distance;
            door.Support = wall;
        }
    }

    private void LinkArmor(ScenePart armor)
    {
        float bestDistance = float.MaxValue;
        foreach (ScenePart wall in sceneParts)
        {
            if (wall.Kind != BuildingPartKind.Wall) continue;
            float distance = Vector3.Distance(armor.Root.transform.position,
                wall.Root.transform.position);
            if (distance > wall.Footprint.y || distance >= bestDistance) continue;
            bestDistance = distance;
            armor.Support = wall;
        }
    }

    private bool FindNearbyFoundation(Vector3 aim, out ScenePart anchor,
        out Vector3 position, out Quaternion rotation)
    {
        anchor = null;
        position = aim;
        rotation = Quaternion.Euler(0f, initialYaw + rotationSteps * 15f, 0f);
        float best = float.MaxValue;
        foreach (ScenePart part in sceneParts)
        {
            if (part.Kind != BuildingPartKind.Foundation) continue;
            for (int side = 0; side < 4; side++)
            {
                Vector3 candidate = AdjacentPosition(part, side);
                float distance = PlanarDistance(aim, candidate);
                float limit = Mathf.Max(part.Footprint.x, part.Footprint.y) * 0.6f;
                if (distance > limit || distance >= best) continue;
                best = distance;
                anchor = part;
                position = candidate;
                rotation = part.Root.transform.rotation;
            }
        }
        return anchor != null;
    }

    private static Vector3 AdjacentPosition(ScenePart anchor, int side)
    {
        Vector3 direction = SideVector(side);
        return anchor.Root.transform.position + anchor.Root.transform.rotation
            * new Vector3(direction.x * anchor.Footprint.x, 0f,
                direction.z * anchor.Footprint.y);
    }

    private static int ClosestSide(ScenePart foundation, Vector3 point)
    {
        Vector3 local = Quaternion.Inverse(foundation.Root.transform.rotation)
            * (point - foundation.Root.transform.position);
        float x = local.x / Mathf.Max(0.01f, foundation.Footprint.x);
        float z = local.z / Mathf.Max(0.01f, foundation.Footprint.y);
        return Mathf.Abs(x) >= Mathf.Abs(z) ? (x >= 0f ? 0 : 2)
            : (z >= 0f ? 1 : 3);
    }

    private static Vector3 SideVector(int side)
    {
        switch (side)
        {
            case 0: return Vector3.right;
            case 1: return Vector3.forward;
            case 2: return Vector3.left;
            default: return Vector3.back;
        }
    }

    private static float SideYaw(int side)
    {
        switch (side)
        {
            case 1: return 270f;
            case 2: return 180f;
            case 3: return 90f;
            default: return 0f;
        }
    }

    private static float PlanarDistance(Vector3 first, Vector3 second)
    {
        return Vector2.Distance(new Vector2(first.x, first.z),
            new Vector2(second.x, second.z));
    }

    private static bool TryTerrainFootprint(Vector3 position, Quaternion rotation,
        Vector3 size, out float height)
    {
        height = 0f;
        float min = float.MaxValue;
        float max = float.MinValue;
        for (int i = 0; i < 5; i++)
        {
            float x = i == 0 ? 0f : (i == 1 || i == 3 ? -0.45f : 0.45f) * size.x;
            float z = i == 0 ? 0f : (i <= 2 ? -0.45f : 0.45f) * size.z;
            Vector3 sample = position + rotation * new Vector3(x, 0f, z);
            if (!TryTerrainHeight(sample, out float ground)) return false;
            if (i == 0) height = ground;
            min = Mathf.Min(min, ground);
            max = Mathf.Max(max, ground);
        }
        return max - min <= 0.4f;
    }

    private static bool TryTerrainHeight(Vector3 point, out float height)
    {
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            if (point.x < origin.x || point.x > origin.x + size.x
                || point.z < origin.z || point.z > origin.z + size.z) continue;
            height = terrain.SampleHeight(point) + origin.y;
            return true;
        }
        height = 0f;
        return false;
    }

    private static bool FootprintsOverlap(Vector3 firstPosition,
        Quaternion firstRotation, Vector2 firstSize, Vector3 secondPosition,
        Quaternion secondRotation, Vector2 secondSize)
    {
        Vector3 firstRight3 = firstRotation * Vector3.right;
        Vector3 firstForward3 = firstRotation * Vector3.forward;
        Vector3 secondRight3 = secondRotation * Vector3.right;
        Vector3 secondForward3 = secondRotation * Vector3.forward;
        Vector2 firstRight = new Vector2(firstRight3.x, firstRight3.z);
        Vector2 firstForward = new Vector2(firstForward3.x, firstForward3.z);
        Vector2 secondRight = new Vector2(secondRight3.x, secondRight3.z);
        Vector2 secondForward = new Vector2(secondForward3.x, secondForward3.z);
        Vector2 delta = new Vector2(secondPosition.x - firstPosition.x,
            secondPosition.z - firstPosition.z);
        bool Separated(Vector2 axis)
        {
            float firstRadius = firstSize.x * 0.5f * Mathf.Abs(Vector2.Dot(firstRight, axis))
                + firstSize.y * 0.5f * Mathf.Abs(Vector2.Dot(firstForward, axis));
            float secondRadius = secondSize.x * 0.5f * Mathf.Abs(Vector2.Dot(secondRight, axis))
                + secondSize.y * 0.5f * Mathf.Abs(Vector2.Dot(secondForward, axis));
            return Mathf.Abs(Vector2.Dot(delta, axis)) >= firstRadius + secondRadius - 0.05f;
        }
        return !Separated(firstRight) && !Separated(firstForward)
            && !Separated(secondRight) && !Separated(secondForward);
    }

    private static Bounds WorldBounds(GameObject root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return new Bounds(root.transform.position, Vector3.one);
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    private static Vector2 OrientedFootprint(Transform root)
    {
        return BuildingFootprint.Measure(root);
    }

    private static BuildingPartKind GetKind(string name)
    {
        switch (name)
        {
            case "Basic Base": return BuildingPartKind.Foundation;
            case "Basic Roof": return BuildingPartKind.Roof;
            case "Basic Wall":
            case "Wall With Door":
            case "Wall With Window": return BuildingPartKind.Wall;
            case "Sliding Door": return BuildingPartKind.Door;
            case "Wall Armor": return BuildingPartKind.Armor;
            case "Garage Door": return BuildingPartKind.GarageDoor;
            default: return BuildingPartKind.Free;
        }
    }

    private static bool TryGetMeshKind(string meshName, string rootName,
        out BuildingPartKind kind, out bool opening)
    {
        opening = false;
        switch (meshName)
        {
            case "basic_base": kind = BuildingPartKind.Foundation; return true;
            case "basic_wall":
            case "basic_wall_window": kind = BuildingPartKind.Wall; return true;
            case "basic_wall_door":
                kind = BuildingPartKind.Wall;
                opening = true;
                return true;
            case "basic_roop": kind = BuildingPartKind.Roof; return true;
            case "slide_door": kind = BuildingPartKind.Door; return true;
            case "garage_door_left":
            case "garage_door_right": kind = BuildingPartKind.Free; return true;
            case "wall_armor": kind = BuildingPartKind.Armor; return true;
            case "polySurface1":
                kind = BuildingPartKind.Free;
                return rootName.StartsWith("Garage Door Frame");
            case "polySurface2":
                kind = BuildingPartKind.Free;
                return rootName.StartsWith("Garage Door Panel");
            default:
                kind = BuildingPartKind.Free;
                return false;
        }
    }
}
