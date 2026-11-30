using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    public sealed class BasicBuildingMode : MonoBehaviour
    {
        private const float FurnitureSnapStep = 0.25f;
        private const float FurnitureEdgeSnapRange = 0.18f;

        [SerializeField] private Camera placementCamera;
        [SerializeField] private FirstPersonController movement;
        [SerializeField] private PrototypeWeapon weapon;
        [SerializeField] private GameObject[] parts;
        [SerializeField] private int structurePartCount;
        [SerializeField] private int bedroomPartCount;
        [SerializeField] private Material hologramMaterial;
        [SerializeField, Min(1f)] private float placementRange = 15f;

        private GameObject preview;
        private Material previewMaterial;
        private Transform builtRoot;
        private readonly List<BuildingPlacedPart> placedParts = new List<BuildingPlacedPart>();
        private BuildingPlacedPart aimedPart;
        private bool weaponWasEnabled;
        private bool active;
        private bool selectionOpen;
        private bool validPlacement;
        private bool furnitureSnapEnabled = true;
        private int selectedIndex;
        private int rotationSteps;
        private float initialYaw;
        private Vector3 previewSize;
        private float previewBottomOffset;
        private float previewTopOffset;
        private Vector3 previewCenterOffset;
        private int selectedCategory;
        private Vector2 menuScroll;
        private BuildingPlacedPart placementSupport;
        private BuildingPlacedPart placementSecondSupport;
        private BuildingPlacedPart garageFirstWall;
        private BuildingPlacedPart garageSecondWall;
        private int placementSide;
        private string placementStatus;
        private GUIStyle panelStyle;
        private GUIStyle labelStyle;
        private GUIStyle crosshairStyle;
        private GUIStyle buttonStyle;
        private GUIStyle cardLabelStyle;
        private readonly ModelPreviewCache menuPreviews = new ModelPreviewCache();

        private Texture GetMenuPreview(int index)
        {
            if (GetKind(parts[index].name) != BuildingPartKind.GarageDoor)
                return menuPreviews.Get(index, parts[index]);
            // The garage entry represents the assembled door, not just its left wall.
            if (Event.current.type != EventType.Repaint) return null;
            if (garageMenuModel == null) garageMenuModel = CreateGarageAssembly();
            if (garageMenuModel != null) garageMenuModel.SetActive(false);
            return menuPreviews.Get(index, garageMenuModel);
        }

        private GameObject garageMenuModel;

        public bool IsActive => active;
        // True while building mode is on; other HUD scripts hide themselves.
        public static bool AnyActive { get; private set; }
        // True while the build part selection menu (mouse UI) is open.
        public bool SelectionOpen => active && selectionOpen;
        public int SelectedIndex => selectedIndex;
        public void CloseForMenu() { if (active) ExitMode(false); }
        public void PrepareSaveRegistry() => RegisterExistingParts();

        public BuildingPlacedPart RestoreBuilding(string prefabName, BuildingPartKind kind,
            Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (builtRoot == null) builtRoot = new GameObject("Player Buildings").transform;
            EnsureRuntimeParts();
            GameObject prefab = FindPrefab(prefabName);
            GameObject placed = kind == BuildingPartKind.GarageDoor ? CreateGarageAssembly()
                : prefab != null ? Instantiate(prefab) : null;
            if (placed == null) throw new System.InvalidOperationException("Missing building prefab: " + prefabName);
            placed.name = prefabName;
            placed.transform.SetParent(builtRoot, false);
            placed.transform.SetPositionAndRotation(position, rotation);
            placed.transform.localScale = scale;
            EnsureFurnitureLight(placed);
            BuildingPlacedPart marker = placed.GetComponent<BuildingPlacedPart>();
            if (marker == null) marker = placed.AddComponent<BuildingPlacedPart>();
            placedParts.Add(marker);
            return marker;
        }

        public void Configure(Camera camera, FirstPersonController controller,
            PrototypeWeapon playerWeapon, GameObject[] buildingParts, Material ghostMaterial,
            int structureCount, int bedroomCount)
        {
            placementCamera = camera;
            movement = controller;
            weapon = playerWeapon;
            parts = buildingParts;
            hologramMaterial = ghostMaterial;
            structurePartCount = structureCount;
            bedroomPartCount = bedroomCount;
            EnsureRuntimeParts();
        }

        private void Awake()
        {
            if (movement == null) movement = GetComponent<FirstPersonController>();
            if (weapon == null) weapon = GetComponent<PrototypeWeapon>();
            if (placementCamera == null && movement != null)
                placementCamera = movement.GetComponentInChildren<Camera>(true);
            EnsureRuntimeParts();
        }

        // Parts that live in Resources instead of the scene's part list (the gun workbench).
        // Added at the end of the Structures category, once.
        private void EnsureRuntimeParts()
        {
            if (parts == null || !Application.isPlaying) return;
            foreach (GameObject part in parts)
                if (part != null && part.name == GunWorkbench.PartName) return;
            GameObject workbench = GunWorkbench.LoadPrefab();
            if (workbench == null) return;
            int at = StructureEnd();
            var list = new List<GameObject>(parts);
            list.Insert(at, workbench);
            parts = list.ToArray();
            if (structurePartCount > 0) structurePartCount++;
        }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (active && selectionOpen) menuPreviews.RenderPending();
            if (active && selectionOpen && Time.timeScale <= 0f)
                Time.timeScale = 1f;
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (active && (movement == null || !movement.enabled))
            {
                ExitMode(true);
                return;
            }
            if (keyboard.bKey.wasPressedThisFrame)
            {
                if (active) ExitMode(false);
                else EnterMode();
                return;
            }
            if (!active) return;
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                ExitMode(false);
                return;
            }
            if (keyboard.tabKey.wasPressedThisFrame)
            {
                SetSelectionOpen(!selectionOpen);
                return;
            }
            if (selectionOpen) return;
            if (keyboard.gKey.wasPressedThisFrame)
                furnitureSnapEnabled = !furnitureSnapEnabled;
            if (keyboard.qKey.wasPressedThisFrame) rotationSteps = (rotationSteps + 23) % 24;
            if (keyboard.eKey.wasPressedThisFrame) rotationSteps = (rotationSteps + 1) % 24;
            UpdatePreview();
            if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
            {
                DemolishAimedPart();
                return;
            }
            if (validPlacement && Mouse.current != null
                && Mouse.current.leftButton.wasPressedThisFrame) PlaceSelectedPart();
        }

        private void EnterMode()
        {
            if (movement == null || !movement.enabled || placementCamera == null
                || parts == null || parts.Length == 0) return;
            EnsureRuntimeParts();
            active = true;
            AnyActive = true;
            movement.BuildingMode = true;
            CursorControl.Refresh();
            initialYaw = Mathf.Round(placementCamera.transform.eulerAngles.y / 90f) * 90f;
            rotationSteps = 0;
            SetSelectionOpen(false);
            if (builtRoot == null)
            {
                GameObject existing = GameObject.Find("Player Buildings");
                if (existing != null) builtRoot = existing.transform;
            }
            RegisterExistingParts();
            if (weapon != null)
            {
                weaponWasEnabled = weapon.enabled;
                weapon.SetVehicleMode(true);
                weapon.enabled = false;
            }
            Shader shader = hologramMaterial != null
                ? hologramMaterial.shader : Shader.Find("Alpha Project/Building Hologram");
            bool customHologram = shader != null
                && shader.name == "Alpha Project/Building Hologram";
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            previewMaterial = hologramMaterial != null
                ? new Material(hologramMaterial) : new Material(shader);
            if (!customHologram)
            {
                previewMaterial.SetFloat("_Surface", 1f);
                previewMaterial.SetFloat("_Blend", 0f);
                previewMaterial.SetFloat("_SrcBlend",
                    (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                previewMaterial.SetFloat("_DstBlend",
                    (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                previewMaterial.SetFloat("_ZWrite", 0f);
                previewMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            previewMaterial.renderQueue = 3000;
            SelectPart(selectedIndex);
        }

        private void ExitMode(bool enteringVehicle)
        {
            if (!active) return;
            active = false;
            AnyActive = false;
            selectionOpen = false;
            validPlacement = false;
            aimedPart = null;
            if (movement != null) movement.BuildingMode = false;
            if (preview != null) Destroy(preview);
            preview = null;
            if (previewMaterial != null) Destroy(previewMaterial);
            previewMaterial = null;
            if (weapon != null)
            {
                weapon.enabled = weaponWasEnabled;
                if (!enteringVehicle) weapon.SetVehicleMode(false);
            }
            CursorControl.Refresh();
        }

        private void SelectPart(int index)
        {
            if (parts == null || parts.Length == 0) return;
            selectedIndex = (index % parts.Length + parts.Length) % parts.Length;
            rotationSteps = 0;
            if (preview != null) Destroy(preview);
            preview = null;
            GameObject prefab = parts[selectedIndex];
            if (prefab == null) return;
            preview = GetKind(prefab.name) == BuildingPartKind.GarageDoor
                ? CreateGarageAssembly() : Instantiate(prefab);
            if (preview == null) return;
            preview.name = DisplayName(prefab.name) + " Preview";
            if (IsFurnitureIndex(selectedIndex))
            {
                if (preview.GetComponentsInChildren<Renderer>(true).Length == 0)
                {
                    GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    marker.name = "Preview Marker";
                    marker.transform.SetParent(preview.transform, false);
                    marker.transform.localScale = Vector3.one * .25f;
                }
                foreach (MonoBehaviour behaviour in preview.GetComponentsInChildren<MonoBehaviour>(true))
                    if (behaviour != null) behaviour.enabled = false;
                foreach (Rigidbody body in preview.GetComponentsInChildren<Rigidbody>(true))
                {
                    body.detectCollisions = false;
                    body.isKinematic = true;
                }
                foreach (Light light in preview.GetComponentsInChildren<Light>(true))
                    light.enabled = false;
            }
            Bounds previewBounds = GetBounds(preview);
            previewBottomOffset = preview.transform.position.y - previewBounds.min.y;
            previewTopOffset = preview.transform.position.y - previewBounds.max.y;
            previewCenterOffset = Quaternion.Inverse(preview.transform.rotation)
                * (previewBounds.center - preview.transform.position);
            previewSize = previewBounds.size;
            if (prefab.name == "Hound Garage")
            {
                Transform platform = preview.transform.Find("Vehicle Support Collider");
                if (platform != null)
                {
                    previewSize.x = Mathf.Abs(platform.lossyScale.x);
                    previewSize.z = Mathf.Abs(platform.lossyScale.z);
                }
                HoundGarageStation station = preview.GetComponent<HoundGarageStation>();
                if (station != null) station.enabled = false;
            }
            SetLayerRecursively(preview.transform, 2);
            foreach (Collider collider in preview.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
            foreach (Renderer renderer in preview.GetComponentsInChildren<Renderer>(true))
            {
                Material[] ghostMaterials = new Material[renderer.sharedMaterials.Length];
                for (int i = 0; i < ghostMaterials.Length; i++) ghostMaterials[i] = previewMaterial;
                renderer.sharedMaterials = ghostMaterials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            preview.SetActive(!selectionOpen);
        }

        private void SetSelectionOpen(bool open)
        {
            selectionOpen = open;
            validPlacement = false;
            if (open)
            {
                selectedCategory = CategoryForIndex(selectedIndex);
                menuScroll = Vector2.zero;
            }
            if (open && Time.timeScale <= 0f) Time.timeScale = 1f;
            CursorControl.Refresh();
            if (preview != null) preview.SetActive(!open);
        }

        private void UpdatePreview()
        {
            if (preview == null || placementCamera == null || selectionOpen) return;
            Ray ray = new Ray(placementCamera.transform.position,
                placementCamera.transform.forward);
            bool hasHit = Physics.Raycast(ray, out RaycastHit hit,
                placementRange, ~(1 << 2), QueryTriggerInteraction.Ignore);
            aimedPart = hasHit
                ? hit.collider.GetComponentInParent<BuildingPlacedPart>() : null;
            placementSupport = null;
            placementSecondSupport = null;
            garageFirstWall = null;
            garageSecondWall = null;
            placementSide = -1;
            placementStatus = "Aim at a valid building location";
            Vector3 position = hasHit ? hit.point : ray.GetPoint(Mathf.Min(6f, placementRange));
            Quaternion rotation = Quaternion.Euler(0f, initialYaw + rotationSteps * 15f, 0f);
            validPlacement = hasHit && TryGetPlacement(hit, ref position, ref rotation);
            preview.transform.SetPositionAndRotation(position, rotation);
            float alpha = 0.38f + 0.1f * Mathf.Sin(Time.time * 4f);
            previewMaterial.SetColor("_BaseColor", validPlacement
                ? new Color(0.15f, 0.95f, 0.35f, alpha)
                : new Color(0.95f, 0.2f, 0.15f, alpha));
        }

        private bool TryGetPlacement(RaycastHit hit, ref Vector3 position,
            ref Quaternion rotation)
        {
            BuildingPartKind kind = GetKind(parts[selectedIndex].name);
            BuildingPlacedPart target = hit.collider.GetComponentInParent<BuildingPlacedPart>();
            switch (kind)
            {
                case BuildingPartKind.Foundation:
                    return TryFoundation(hit, target, ref position, ref rotation);
                case BuildingPartKind.Wall:
                    return TryWall(hit, target, ref position, ref rotation);
                case BuildingPartKind.Roof:
                    return TryRoof(hit, target, ref position, ref rotation);
                case BuildingPartKind.Door:
                    return TryDoor(target, ref position, ref rotation);
                case BuildingPartKind.Armor:
                    return TryArmor(hit, target, ref position, ref rotation);
                case BuildingPartKind.GarageDoor:
                    return TryGarageDoor(hit, target, ref position, ref rotation);
                default:
                    if (IsFurnitureIndex(selectedIndex))
                        return TryFurniture(hit, ref position, ref rotation);
                    if (parts[selectedIndex].name == "Hound Garage")
                        return TryGarage(hit, ref position, ref rotation);
                    if (parts[selectedIndex].name == GunWorkbench.PartName)
                        return TryWorkbench(hit, ref position);
                    placementStatus = "Free placement";
                    return true;
            }
        }

        private bool TryFurniture(RaycastHit hit, ref Vector3 position,
            ref Quaternion rotation)
        {
            string name = parts[selectedIndex].name;
            if (name == "DEC_DiningPendantLight")
            {
                if (hit.normal.y > -0.65f)
                {
                    placementStatus = "Pendant light: aim at a ceiling";
                    return false;
                }
                position = furnitureSnapEnabled
                    ? SnapFurnitureToSurface(hit, rotation) : hit.point;
                position.y = hit.point.y + previewTopOffset;
                placementStatus = furnitureSnapEnabled
                    ? "Pendant light: snapped to ceiling grid"
                    : "Pendant light: place on ceiling";
                return true;
            }
            if (name.StartsWith("wall_lamp_") || name.Contains("FlatTVWall"))
            {
                if (Mathf.Abs(hit.normal.y) > 0.25f)
                {
                    placementStatus = "Wall fixture: aim at a wall";
                    return false;
                }
                Vector3 outward = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
                rotation = name.StartsWith("wall_lamp_")
                    ? Quaternion.FromToRotation(Vector3.left, outward)
                    : Quaternion.LookRotation(outward);
                position = hit.point + outward * 0.02f;
                if (furnitureSnapEnabled)
                    position = SnapWallFixture(hit, outward);
                placementStatus = furnitureSnapEnabled
                    ? "Wall fixture: snapped to wall grid"
                    : "Wall fixture: place on wall";
                return true;
            }
            if (hit.normal.y < 0.65f)
            {
                placementStatus = "Furniture: aim at a level surface";
                return false;
            }
            position = hit.point + Vector3.up * previewBottomOffset;
            if (furnitureSnapEnabled)
            {
                position = SnapFurnitureToSurface(hit, rotation);
                bool edgeSnapped = SnapToFurnitureEdge(ref position, rotation);
                placementStatus = edgeSnapped
                    ? "Furniture: snapped beside furniture"
                    : "Furniture: snapped to surface grid";
            }
            else placementStatus = "Furniture: place on surface";
            return true;
        }

        private Vector3 SnapWallFixture(RaycastHit hit, Vector3 outward)
        {
            BuildingPlacedPart wall = hit.collider.GetComponentInParent<BuildingPlacedPart>();
            Vector3 origin = wall != null ? wall.transform.position
                : hit.collider.transform.position;
            Vector3 right = Vector3.Cross(Vector3.up, outward).normalized;
            Vector3 delta = hit.point - origin;
            float across = Vector3.Dot(delta, right);
            float height = Vector3.Dot(delta, Vector3.up);
            return hit.point
                + right * (Mathf.Round(across / FurnitureSnapStep) * FurnitureSnapStep - across)
                + Vector3.up * (Mathf.Round(height / FurnitureSnapStep) * FurnitureSnapStep - height)
                + outward * 0.02f;
        }

        private Vector3 SnapFurnitureToSurface(RaycastHit hit, Quaternion rotation)
        {
            BuildingPlacedPart surfacePart = hit.collider.GetComponentInParent<BuildingPlacedPart>();
            Transform surface = surfacePart != null ? surfacePart.transform
                : hit.collider.transform;
            Vector3 centerOffset = rotation * new Vector3(
                previewCenterOffset.x, 0f, previewCenterOffset.z);
            Quaternion gridRotation = Quaternion.Euler(0f, surface.eulerAngles.y, 0f);
            Vector3 local = Quaternion.Inverse(gridRotation)
                * (hit.point + centerOffset - surface.position);
            local.x = Mathf.Round(local.x / FurnitureSnapStep) * FurnitureSnapStep;
            local.z = Mathf.Round(local.z / FurnitureSnapStep) * FurnitureSnapStep;
            Vector3 snapped = surface.position + gridRotation * local - centerOffset;
            snapped.y = hit.point.y + previewBottomOffset;
            return snapped;
        }

        private bool SnapToFurnitureEdge(ref Vector3 position, Quaternion rotation)
        {
            float yaw = rotation.eulerAngles.y;
            if (Mathf.Abs(Mathf.DeltaAngle(yaw, Mathf.Round(yaw / 90f) * 90f)) > 2f)
                return false;
            preview.transform.SetPositionAndRotation(position, rotation);
            Bounds moving = GetBounds(preview);
            float bestDistance = FurnitureEdgeSnapRange;
            Vector3 bestOffset = Vector3.zero;
            foreach (BuildingPlacedPart part in placedParts)
            {
                if (part == null || !part.gameObject.activeInHierarchy
                    || part.Kind != BuildingPartKind.Free || part.name == "Hound Garage")
                    continue;
                float otherYaw = part.transform.eulerAngles.y;
                if (Mathf.Abs(Mathf.DeltaAngle(otherYaw,
                    Mathf.Round(otherYaw / 90f) * 90f)) > 2f) continue;
                Bounds other = GetBounds(part.gameObject);
                if (Mathf.Abs(other.min.y - moving.min.y) > 0.12f) continue;
                if (Mathf.Min(moving.max.z, other.max.z)
                    - Mathf.Max(moving.min.z, other.min.z) > 0.1f)
                {
                    TryFurnitureEdge(other.min.x - moving.max.x, Vector3.right,
                        ref bestDistance, ref bestOffset);
                    TryFurnitureEdge(other.max.x - moving.min.x, Vector3.right,
                        ref bestDistance, ref bestOffset);
                }
                if (Mathf.Min(moving.max.x, other.max.x)
                    - Mathf.Max(moving.min.x, other.min.x) > 0.1f)
                {
                    TryFurnitureEdge(other.min.z - moving.max.z, Vector3.forward,
                        ref bestDistance, ref bestOffset);
                    TryFurnitureEdge(other.max.z - moving.min.z, Vector3.forward,
                        ref bestDistance, ref bestOffset);
                }
            }
            if (bestOffset == Vector3.zero) return false;
            position += bestOffset;
            return true;
        }

        private static void TryFurnitureEdge(float gap, Vector3 direction,
            ref float bestDistance, ref Vector3 bestOffset)
        {
            float distance = Mathf.Abs(gap);
            if (distance >= bestDistance || distance < 0.001f) return;
            bestDistance = distance;
            bestOffset = direction * gap;
        }

        // Gun workbench: stands on open ground or on a floor, turned with Q / E.
        private bool TryWorkbench(RaycastHit hit, ref Vector3 position)
        {
            if (hit.normal.y < 0.65f)
            {
                placementStatus = GameLanguage.T("작업대: 땅이나 바닥을 조준하세요",
                    "Workbench: aim at the ground or a floor");
                return false;
            }
            position = hit.point;
            position.y = hit.point.y + previewBottomOffset;
            placementStatus = GameLanguage.T("작업대: 설치 가능 (E로 총기 개조)",
                "Workbench: place here (E to mod guns)");
            return true;
        }

        private bool IsFurnitureIndex(int index) => index >= StructureEnd();

        private int StructureEnd() => structurePartCount > 0
            ? Mathf.Min(structurePartCount, parts.Length) : parts.Length;

        private int BedroomEnd() => Mathf.Min(parts.Length,
            StructureEnd() + Mathf.Max(0, bedroomPartCount));

        private int CategoryForIndex(int index) => index < StructureEnd() ? 0
            : index < BedroomEnd() ? 1 : 2;

        private int CategoryStart(int category) => category == 0 ? 0
            : category == 1 ? StructureEnd() : BedroomEnd();

        private int CategoryEnd(int category) => category == 0 ? StructureEnd()
            : category == 1 ? BedroomEnd() : parts.Length;

        private bool TryGarage(RaycastHit hit, ref Vector3 position,
            ref Quaternion rotation)
        {
            if (!(hit.collider is TerrainCollider))
            {
                placementStatus = "Garage: aim at terrain";
                return false;
            }
            if (!TryTerrainFootprint(position, rotation, previewSize, out float groundY))
            {
                placementStatus = "Garage: level terrain required";
                return false;
            }
            position.y = groundY;
            Collider[] obstacles = Physics.OverlapBox(position + Vector3.up * 1.5f,
                new Vector3(previewSize.x * .5f, 1.5f, previewSize.z * .5f),
                rotation, ~0, QueryTriggerInteraction.Ignore);
            foreach (Collider obstacle in obstacles)
            {
                if (obstacle is TerrainCollider) continue;
                placementStatus = "Garage: space is occupied";
                return false;
            }
            placementStatus = "Garage: place on level terrain";
            return true;
        }

        private bool TryFoundation(RaycastHit hit, BuildingPlacedPart target,
            ref Vector3 position, ref Quaternion rotation)
        {
            BuildingPlacedPart anchor = target != null ? target.Foundation : null;
            if (anchor == null && !(hit.collider is TerrainCollider))
            {
                placementStatus = "Foundation: terrain only";
                return false;
            }
            if (anchor != null)
            {
                int side = ClosestSide(anchor, hit.point);
                position = AdjacentPosition(anchor, side);
                rotation = anchor.transform.rotation;
            }
            else if (!FindNearbyFoundation(hit.point, out anchor, out position, out rotation))
                position = new Vector3(Mathf.Round(hit.point.x * 2f) * 0.5f,
                    hit.point.y, Mathf.Round(hit.point.z * 2f) * 0.5f);
            if (anchor != null)
            {
                position.y = GetBounds(anchor.gameObject).max.y - previewSize.y;
            }
            else
            {
                if (!TryTerrainFootprint(position, rotation, previewSize, out float groundY))
                {
                    placementStatus = "Foundation: level terrain required";
                    return false;
                }
                position.y = groundY - previewSize.y * BuildingPlacedPart.FoundationBuriedFraction;
            }
            if (OverlapsFoundation(position, rotation, previewSize))
            {
                placementStatus = "Foundation: space is occupied";
                return false;
            }
            placementStatus = anchor == null ? "Foundation: place on terrain"
                : "Foundation: snapped to adjacent foundation";
            return true;
        }

        private bool TryWall(RaycastHit hit, BuildingPlacedPart target,
            ref Vector3 position, ref Quaternion rotation)
        {
            BuildingPlacedPart foundation = target == null ? null
                : target.Kind == BuildingPartKind.Foundation ? target : target.Foundation;
            if (foundation == null)
            {
                placementStatus = "Wall / window / door frame: aim at a foundation edge";
                return false;
            }
            int side = ClosestSide(foundation, hit.point);
            Vector3 local = SideVector(side);
            position = foundation.transform.position + foundation.transform.rotation *
                new Vector3(local.x * foundation.Footprint.x * 0.5f,
                    0f, local.z * foundation.Footprint.y * 0.5f);
            position.y = GetBounds(foundation.gameObject).max.y;
            rotation = foundation.transform.rotation * Quaternion.Euler(0f, SideYaw(side), 0f);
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

        private bool TryRoof(RaycastHit hit, BuildingPlacedPart target, ref Vector3 position,
            ref Quaternion rotation)
        {
            if (target != null && target.Kind == BuildingPartKind.Roof)
            {
                BuildingPlacedPart source = target.Foundation;
                if (source == null) return false;
                Vector3 expected = AdjacentPosition(source,
                    ClosestSide(source, hit.point));
                foreach (BuildingPlacedPart part in placedParts)
                {
                    if (part == null || part.Kind != BuildingPartKind.Foundation
                        || Vector2.Distance(new Vector2(part.transform.position.x,
                            part.transform.position.z),
                            new Vector2(expected.x, expected.z)) > 0.25f) continue;
                    if (FindPart(BuildingPartKind.Roof, part, -1) != null) break;
                    position = part.transform.position;
                    position.y = target.transform.position.y;
                    rotation = target.transform.rotation;
                    placementSupport = part;
                    placementStatus = "Roof: snapped beside roof";
                    return true;
                }
                placementStatus = "Roof: adjacent empty foundation required";
                return false;
            }
            BuildingPlacedPart wall = target != null && target.Kind == BuildingPartKind.Door
                ? target.Support : target;
            if (wall == null || (wall.Kind != BuildingPartKind.Wall
                && wall.Kind != BuildingPartKind.GarageDoor) || wall.Foundation == null)
            {
                placementStatus = "Roof: aim at a built wall";
                return false;
            }
            BuildingPlacedPart foundation = wall.Foundation;
            if (wall.Kind == BuildingPartKind.GarageDoor
                && wall.SecondarySupport != null
                && Vector3.Distance(hit.point, wall.SecondarySupport.transform.position)
                    < Vector3.Distance(hit.point, foundation.transform.position))
                foundation = wall.SecondarySupport;
            position = foundation.transform.position;
            position.y = wall.Kind == BuildingPartKind.GarageDoor
                ? GarageDoorAssembly.StructuralTop(wall.gameObject)
                : GetBounds(wall.gameObject).max.y;
            rotation = foundation.transform.rotation;
            if (FindPart(BuildingPartKind.Roof, foundation, -1) != null)
            {
                placementStatus = "Roof is already installed here";
                return false;
            }
            placementSupport = foundation;
            placementStatus = "Roof: snapped above wall";
            return true;
        }

        private bool TryDoor(BuildingPlacedPart target, ref Vector3 position,
            ref Quaternion rotation)
        {
            if (target == null || target.Kind != BuildingPartKind.Wall
                || !target.HasDoorOpening)
            {
                placementStatus = "Sliding door: aim at a wall with door opening";
                return false;
            }
            if (FindPart(BuildingPartKind.Door, target, -1) != null)
            {
                placementStatus = "Door opening is occupied";
                return false;
            }
            if (target.transform.Find("Sliding Door") != null)
            {
                placementStatus = "Door opening is occupied";
                return false;
            }
            position = target.transform.position;
            rotation = target.transform.rotation;
            placementSupport = target;
            placementStatus = "Sliding door: snapped into opening";
            return true;
        }

        private bool TryArmor(RaycastHit hit, BuildingPlacedPart target,
            ref Vector3 position, ref Quaternion rotation)
        {
            if (target == null || target.Kind != BuildingPartKind.Wall)
            {
                placementStatus = "Wall Armor: aim at a wall face";
                return false;
            }
            Vector3 normal = Quaternion.Inverse(target.transform.rotation) * hit.normal;
            if (Mathf.Abs(normal.x) < 0.5f || target.Footprint.y < previewSize.z)
            {
                placementStatus = "Wall Armor: aim at a flat wall face";
                return false;
            }
            float face = Mathf.Sign(normal.x);
            Vector3 localHit = Quaternion.Inverse(target.transform.rotation)
                * (hit.point - target.transform.position);
            float z = Mathf.Clamp(localHit.z,
                -(target.Footprint.y - previewSize.z) * 0.5f,
                (target.Footprint.y - previewSize.z) * 0.5f);
            float x = face * (target.Footprint.x + previewSize.x) * 0.5f;
            position = target.transform.position
                + target.transform.rotation * new Vector3(x, 0f, z);
            Bounds wallBounds = GetBounds(target.gameObject);
            position.y = Mathf.Clamp(hit.point.y - previewSize.y * 0.5f,
                wallBounds.min.y, wallBounds.max.y - previewSize.y);
            rotation = target.transform.rotation
                * Quaternion.Euler(0f, face > 0f ? 0f : 180f, 0f);
            foreach (BuildingPlacedPart part in placedParts)
            {
                if (part == null || part.Kind != BuildingPartKind.Armor
                    || part.Support != target) continue;
                Vector3 delta = Quaternion.Inverse(target.transform.rotation)
                    * (part.transform.position - position);
                if (Mathf.Abs(delta.x) < previewSize.x
                    && Mathf.Abs(delta.z) < previewSize.z
                    && Mathf.Abs(delta.y) < previewSize.y)
                {
                    placementStatus = "Wall Armor: space is occupied";
                    return false;
                }
            }
            placementSupport = target;
            placementStatus = "Wall Armor: attached to wall";
            return true;
        }

        private bool TryGarageDoor(RaycastHit hit, BuildingPlacedPart target,
            ref Vector3 position, ref Quaternion rotation)
        {
            if (!IsBasicWall(target) || target.Foundation == null)
            {
                placementStatus = "Garage Door: aim at a Basic Wall";
                return false;
            }
            BuildingPlacedPart neighbor = null;
            float best = float.MaxValue;
            Vector3 aim = Quaternion.Inverse(target.transform.rotation)
                * (hit.point - target.transform.position);
            foreach (BuildingPlacedPart part in placedParts)
            {
                if (part == target || !IsBasicWall(part) || part.Foundation == null
                    || part.Foundation == target.Foundation
                    || part.WallSide != target.WallSide
                    || Quaternion.Angle(part.transform.rotation,
                        target.transform.rotation) > 1f) continue;
                Vector3 delta = Quaternion.Inverse(target.transform.rotation)
                    * (part.transform.position - target.transform.position);
                float width = target.Footprint.y;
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
            Vector3 offset = Quaternion.Inverse(target.transform.rotation)
                * (neighbor.transform.position - target.transform.position);
            garageFirstWall = offset.z > 0f ? target : neighbor;
            garageSecondWall = offset.z > 0f ? neighbor : target;
            placementSupport = garageFirstWall.Foundation;
            placementSecondSupport = garageSecondWall.Foundation;
            placementSide = garageFirstWall.WallSide;
            position = (garageFirstWall.transform.position
                + garageSecondWall.transform.position) * 0.5f;
            rotation = garageFirstWall.transform.rotation
                * Quaternion.Euler(0f, 180f, 0f);
            placementStatus = "Garage Door: replaces two Basic Walls";
            return true;
        }

        private static bool IsBasicWall(BuildingPlacedPart part)
        {
            return part != null && part.Kind == BuildingPartKind.Wall
                && part.transform.Find("basic_wall") != null;
        }

        private bool FindNearbyFoundation(Vector3 aim, out BuildingPlacedPart anchor,
            out Vector3 position, out Quaternion rotation)
        {
            anchor = null;
            position = aim;
            rotation = Quaternion.Euler(0f, initialYaw + rotationSteps * 15f, 0f);
            if (placedParts.Count == 0) return false;
            float best = float.MaxValue;
            foreach (BuildingPlacedPart part in placedParts)
            {
                if (part == null || part.Kind != BuildingPartKind.Foundation) continue;
                for (int side = 0; side < 4; side++)
                {
                    Vector3 candidate = AdjacentPosition(part, side);
                    float distance = Vector2.Distance(new Vector2(aim.x, aim.z),
                        new Vector2(candidate.x, candidate.z));
                    float limit = Mathf.Max(part.Footprint.x, part.Footprint.y) * 0.6f;
                    if (distance >= best || distance > limit) continue;
                    best = distance;
                    anchor = part;
                    position = candidate;
                    rotation = part.transform.rotation;
                }
            }
            return anchor != null;
        }

        private static Vector3 AdjacentPosition(BuildingPlacedPart anchor, int side)
        {
            Vector3 local = SideVector(side);
            return anchor.transform.position + anchor.transform.rotation *
                new Vector3(local.x * anchor.Footprint.x, 0f,
                    local.z * anchor.Footprint.y);
        }

        private static int ClosestSide(BuildingPlacedPart foundation, Vector3 point)
        {
            Vector3 local = Quaternion.Inverse(foundation.transform.rotation) *
                (point - foundation.transform.position);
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

        private static bool TryTerrainFootprint(Vector3 position, Quaternion rotation,
            Vector3 size, out float groundY)
        {
            groundY = 0f;
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int i = 0; i < 5; i++)
            {
                float x = i == 0 ? 0f : (i == 1 || i == 3 ? -0.45f : 0.45f) * size.x;
                float z = i == 0 ? 0f : (i <= 2 ? -0.45f : 0.45f) * size.z;
                Vector3 sample = position + rotation * new Vector3(x, 0f, z);
                if (!TryTerrainHeight(sample, out float height)) return false;
                if (i == 0) groundY = height;
                min = Mathf.Min(min, height);
                max = Mathf.Max(max, height);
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

        private bool OverlapsFoundation(Vector3 position, Quaternion rotation, Vector3 size)
        {
            if (placedParts.Count == 0) return false;
            foreach (BuildingPlacedPart part in placedParts)
            {
                if (part == null || part.Kind != BuildingPartKind.Foundation) continue;
                if (FootprintsOverlap(position, rotation,
                    new Vector2(size.x, size.z), part.transform.position,
                    part.transform.rotation, part.Footprint)) return true;
            }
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
                return Mathf.Abs(Vector2.Dot(delta, axis))
                    >= firstRadius + secondRadius - 0.05f;
            }
            return !Separated(firstRight) && !Separated(firstForward)
                && !Separated(secondRight) && !Separated(secondForward);
        }

        private BuildingPlacedPart FindPart(BuildingPartKind kind,
            BuildingPlacedPart support, int side)
        {
            foreach (BuildingPlacedPart part in placedParts)
                if (part != null
                    && (part.Kind == kind || kind == BuildingPartKind.Wall
                        && part.Kind == BuildingPartKind.GarageDoor)
                    && (part.Support == support || kind == BuildingPartKind.Wall
                        && part.SecondarySupport == support)
                    && (side < 0 || part.WallSide == side)) return part;
            return null;
        }

        private void PlaceSelectedPart()
        {
            GameObject prefab = parts[selectedIndex];
            if (prefab == null || preview == null) return;
            if (builtRoot == null) builtRoot = new GameObject("Player Buildings").transform;
            if (GetKind(prefab.name) == BuildingPartKind.GarageDoor)
            {
                PlaceGarageDoor();
                return;
            }
            GameObject placed = Instantiate(prefab, preview.transform.position,
                preview.transform.rotation, builtRoot);
            placed.name = prefab.name;
            if (IsFurnitureIndex(selectedIndex)) EnsureFurnitureLight(placed);
            BuildingPlacedPart marker = placed.GetComponent<BuildingPlacedPart>();
            if (marker == null) marker = placed.AddComponent<BuildingPlacedPart>();
            marker.Initialize(GetKind(prefab.name), placementSupport, placementSide,
                new Vector2(previewSize.x, previewSize.z), prefab.name == "Wall With Door");
            placedParts.Add(marker);
            GameplayFeedback.Build(placed.transform.position);
        }

        private static void EnsureFurnitureLight(GameObject placed)
        {
            string name = placed.name;
            bool decorativeLamp = name.StartsWith("wall_lamp_")
                || name.StartsWith("tall_lamp_") || name.StartsWith("short_lamp_")
                || name == "DEC_DiningPendantLight";
            if (!decorativeLamp || placed.GetComponentInChildren<Light>(true) != null) return;
            Bounds bounds = GetBounds(placed);
            GameObject source = new GameObject("Warm Lamp Light");
            source.transform.SetParent(placed.transform, true);
            float heightFraction = name == "DEC_DiningPendantLight" ? 0.2f
                : name.StartsWith("wall_lamp_") ? 0.5f : 0.7f;
            source.transform.position = new Vector3(bounds.center.x,
                Mathf.Lerp(bounds.min.y, bounds.max.y, heightFraction), bounds.center.z);
            Light light = source.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.83f, 0.62f);
            light.intensity = 1.5f;
            light.range = 6f;
            light.shadows = LightShadows.None;
        }

        private void PlaceGarageDoor()
        {
            if (garageFirstWall == null || garageSecondWall == null) return;
            GameObject placed = CreateGarageAssembly();
            if (placed == null) return;
            placed.transform.SetParent(builtRoot, false);
            placed.transform.SetPositionAndRotation(preview.transform.position,
                preview.transform.rotation);
            BuildingPlacedPart marker = placed.AddComponent<BuildingPlacedPart>();
            marker.Initialize(BuildingPartKind.GarageDoor, placementSupport,
                placementSide, new Vector2(previewSize.x, previewSize.z), false,
                placementSecondSupport);

            HashSet<BuildingPlacedPart> removed = new HashSet<BuildingPlacedPart>
            {
                garageFirstWall, garageSecondWall
            };
            IncludeSupportedParts(removed);
            foreach (BuildingPlacedPart part in removed)
            {
                placedParts.Remove(part);
                part.gameObject.SetActive(false);
                Destroy(part.gameObject);
            }
            placedParts.Add(marker);
            garageFirstWall = null;
            garageSecondWall = null;
            GameplayFeedback.Build(placed.transform.position);
        }

        private GameObject CreateGarageAssembly()
        {
            GameObject left = FindPrefab("Garage Door Left");
            GameObject right = FindPrefab("Garage Door Right");
            GameObject frame = FindPrefab("Garage Door Frame");
            GameObject panel = FindPrefab("Garage Door Panel");
            GameObject wall = FindPrefab("Basic Wall");
            if (wall == null) return null;
            return GarageDoorAssembly.Create(left, right, frame, panel,
                GetOrientedFootprint(wall.transform).y);
        }

        private GameObject FindPrefab(string name)
        {
            foreach (GameObject part in parts)
                if (part != null && part.name == name) return part;
            return null;
        }

        private void RegisterExistingParts()
        {
            placedParts.Clear();
            foreach (BuildingPlacedPart part in FindObjectsByType<BuildingPlacedPart>())
            {
                if (part.gameObject.layer == 2) continue;
                if (part.GetComponentInChildren<MeshFilter>() != null)
                    part.Initialize(part.Kind, part.Support, part.WallSide,
                        GetOrientedFootprint(part.transform), part.HasDoorOpening,
                        part.SecondarySupport);
                placedParts.Add(part);
            }

            // Prefabs dragged into a scene have no runtime marker yet. Mesh names
            // identify structural parts even if their prefab instances were renamed.
            foreach (MeshRenderer renderer in FindObjectsByType<MeshRenderer>())
            {
                Transform root = renderer.transform.parent;
                if (root == null || root.gameObject.layer == 2) continue;
                if (root.name == "Sliding Door" && root.parent != null
                    && root.parent.Find("basic_wall_door") != null) continue;
                if (root.GetComponentInParent<BuildingPlacedPart>() != null) continue;
                if (!TryGetMeshKind(renderer.gameObject.name, root.name,
                    out BuildingPartKind kind, out bool doorOpening)) continue;
                bool assembledWall = renderer.gameObject.name == "basic_wall_door"
                    && root.Find("Sliding Door/slide_door") != null;
                if (!assembledWall
                    && root.GetComponentsInChildren<MeshRenderer>().Length != 1) continue;
                BuildingPlacedPart part = root.GetComponent<BuildingPlacedPart>();
                if (part == null) part = root.gameObject.AddComponent<BuildingPlacedPart>();
                if (part.Footprint.x <= 0f || part.Footprint.y <= 0f)
                    part.Initialize(kind, null, -1, GetOrientedFootprint(root), doorOpening);
                if (!placedParts.Contains(part)) placedParts.Add(part);
            }

            foreach (BuildingPlacedPart part in placedParts)
                if (part != null && part.Kind == BuildingPartKind.Wall && part.Support == null)
                    LinkSceneWall(part);
            foreach (BuildingPlacedPart part in placedParts)
                if (part != null && part.Kind == BuildingPartKind.Roof && part.Support == null)
                    LinkSceneRoof(part);
            foreach (BuildingPlacedPart part in placedParts)
                if (part != null && part.Kind == BuildingPartKind.Door && part.Support == null)
                    LinkSceneDoor(part);
            foreach (BuildingPlacedPart part in placedParts)
                if (part != null && part.Kind == BuildingPartKind.Armor && part.Support == null)
                    LinkSceneArmor(part);
        }

        private void LinkSceneWall(BuildingPlacedPart wall)
        {
            BuildingPlacedPart bestFoundation = null;
            int bestSide = -1;
            float bestScore = float.MaxValue;
            foreach (BuildingPlacedPart foundation in placedParts)
            {
                if (foundation == null || foundation.Kind != BuildingPartKind.Foundation) continue;
                float top = GetBounds(foundation.gameObject).max.y;
                float vertical = Mathf.Abs(wall.transform.position.y - top);
                if (vertical > 0.6f) continue;
                for (int side = 0; side < 4; side++)
                {
                    Vector3 direction = SideVector(side);
                    Vector3 expected = foundation.transform.position
                        + foundation.transform.rotation * new Vector3(
                            direction.x * foundation.Footprint.x * 0.5f, 0f,
                            direction.z * foundation.Footprint.y * 0.5f);
                    float distance = Vector2.Distance(
                        new Vector2(wall.transform.position.x, wall.transform.position.z),
                        new Vector2(expected.x, expected.z));
                    float tolerance = Mathf.Max(0.6f,
                        Mathf.Min(foundation.Footprint.x, foundation.Footprint.y) * 0.2f);
                    float score = distance + vertical;
                    if (distance > tolerance || score >= bestScore) continue;
                    bestScore = score;
                    bestFoundation = foundation;
                    bestSide = side;
                }
            }
            if (bestFoundation != null)
                wall.Initialize(BuildingPartKind.Wall, bestFoundation, bestSide,
                    wall.Footprint, wall.HasDoorOpening);
        }

        private void LinkSceneRoof(BuildingPlacedPart roof)
        {
            BuildingPlacedPart bestFoundation = null;
            float bestScore = float.MaxValue;
            foreach (BuildingPlacedPart wall in placedParts)
            {
                if (wall == null || (wall.Kind != BuildingPartKind.Wall
                    && wall.Kind != BuildingPartKind.GarageDoor)
                    || wall.Foundation == null) continue;
                for (int slot = 0; slot < 2; slot++)
                {
                    BuildingPlacedPart foundation = slot == 0
                        ? wall.Foundation : wall.SecondarySupport;
                    if (foundation == null) continue;
                    float distance = Vector2.Distance(
                        new Vector2(roof.transform.position.x, roof.transform.position.z),
                        new Vector2(foundation.transform.position.x,
                            foundation.transform.position.z));
                    float tolerance = Mathf.Max(0.6f,
                        Mathf.Min(foundation.Footprint.x, foundation.Footprint.y) * 0.2f);
                    float vertical = Mathf.Abs(roof.transform.position.y
                        - GetBounds(wall.gameObject).max.y);
                    float score = distance + vertical;
                    if (distance > tolerance || vertical > 0.6f || score >= bestScore) continue;
                    bestScore = score;
                    bestFoundation = foundation;
                }
            }
            if (bestFoundation != null)
                roof.Initialize(BuildingPartKind.Roof, bestFoundation, -1,
                    roof.Footprint, false);
        }

        private void LinkSceneDoor(BuildingPlacedPart door)
        {
            BuildingPlacedPart bestWall = null;
            float bestDistance = float.MaxValue;
            foreach (BuildingPlacedPart wall in placedParts)
            {
                if (wall == null || wall.Kind != BuildingPartKind.Wall
                    || !wall.HasDoorOpening) continue;
                float distance = Vector3.Distance(door.transform.position,
                    wall.transform.position);
                if (distance > 0.6f || distance >= bestDistance) continue;
                bestDistance = distance;
                bestWall = wall;
            }
            if (bestWall != null)
                door.Initialize(BuildingPartKind.Door, bestWall, -1,
                    door.Footprint, false);
        }

        private void LinkSceneArmor(BuildingPlacedPart armor)
        {
            BuildingPlacedPart bestWall = null;
            float bestDistance = float.MaxValue;
            foreach (BuildingPlacedPart wall in placedParts)
            {
                if (wall == null || wall.Kind != BuildingPartKind.Wall) continue;
                float distance = Vector3.Distance(armor.transform.position,
                    wall.transform.position);
                if (distance >= bestDistance || distance > wall.Footprint.y) continue;
                bestDistance = distance;
                bestWall = wall;
            }
            if (bestWall != null)
                armor.Initialize(BuildingPartKind.Armor, bestWall, -1,
                    armor.Footprint, false);
        }

        private static Vector2 GetOrientedFootprint(Transform root)
        {
            return BuildingFootprint.Measure(root);
        }

        private static bool TryGetMeshKind(string meshName, string rootName,
            out BuildingPartKind kind, out bool doorOpening)
        {
            doorOpening = false;
            switch (meshName)
            {
                case "basic_base": kind = BuildingPartKind.Foundation; return true;
                case "basic_wall":
                case "basic_wall_window": kind = BuildingPartKind.Wall; return true;
                case "basic_wall_door":
                    kind = BuildingPartKind.Wall;
                    doorOpening = true;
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

        private void DemolishAimedPart()
        {
            if (aimedPart == null || !placedParts.Contains(aimedPart)) return;
            HashSet<BuildingPlacedPart> removed = new HashSet<BuildingPlacedPart>
            {
                aimedPart
            };
            IncludeSupportedParts(removed);

            HashSet<BuildingPlacedPart> affectedFoundations =
                new HashSet<BuildingPlacedPart>();
            foreach (BuildingPlacedPart part in removed)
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
            // A roof needs at least one wall on its foundation.
            foreach (BuildingPlacedPart foundation in affectedFoundations)
            {
                bool hasWall = false;
                foreach (BuildingPlacedPart part in placedParts)
                    if (part != null && !removed.Contains(part)
                        && (part.Kind == BuildingPartKind.Wall
                            || part.Kind == BuildingPartKind.GarageDoor)
                        && (part.Support == foundation
                            || part.SecondarySupport == foundation))
                        hasWall = true;
                if (!hasWall)
                {
                    foreach (BuildingPlacedPart part in placedParts)
                        if (part != null && part.Kind == BuildingPartKind.Roof
                            && part.Support == foundation) removed.Add(part);
                }
            }

            foreach (BuildingPlacedPart part in removed)
            {
                placedParts.Remove(part);
                part.gameObject.SetActive(false);
                Destroy(part.gameObject);
            }
            aimedPart = null;
            validPlacement = false;
        }

        private void IncludeSupportedParts(HashSet<BuildingPlacedPart> removed)
        {
            bool added;
            do
            {
                added = false;
                foreach (BuildingPlacedPart part in placedParts)
                    if (part != null && (part.Support != null
                        && removed.Contains(part.Support) || part.SecondarySupport != null
                        && removed.Contains(part.SecondarySupport)) && removed.Add(part))
                        added = true;
            } while (added);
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
                case "Garage Door Left": return BuildingPartKind.GarageDoor;
                default: return BuildingPartKind.Free;
            }
        }

        private static bool IsHiddenPart(string name)
        {
            return name == "Garage Door Right" || name == "Garage Door Frame"
                || name == "Garage Door Panel" || name == "Sliding Door";
        }

        private static string DisplayName(string name)
        {
            if (name == "Garage Door Left") return "Garage Door";
            if (name == "Hound Garage") return "Garage";
            if (name == GunWorkbench.PartName) return GameLanguage.T("총기 작업대", "Gun Workbench");
            return name.Replace('_', ' ');
        }

        private int VisiblePartCount()
        {
            int count = 0;
            foreach (GameObject part in parts)
                if (part != null && !IsHiddenPart(part.name)) count++;
            return count;
        }

        private int VisiblePartNumber(int index)
        {
            int count = 0;
            for (int i = 0; i <= index; i++)
                if (parts[i] != null && !IsHiddenPart(parts[i].name)) count++;
            return count;
        }

        private static Bounds GetBounds(GameObject root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return new Bounds(root.transform.position, Vector3.one);
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            foreach (Transform child in root) SetLayerRecursively(child, layer);
        }

        private void OnDisable()
        {
            if (active) ExitMode(movement == null || !movement.enabled);
            menuPreviews.Dispose();
            if (garageMenuModel != null) Destroy(garageMenuModel);
            garageMenuModel = null;
        }

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (!active || parts == null || parts.Length == 0) return;
            if (panelStyle == null)
            {
                panelStyle = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 26,
                    alignment = TextAnchor.UpperCenter
                };
                labelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 20,
                    alignment = TextAnchor.MiddleLeft
                };
                crosshairStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 30,
                    alignment = TextAnchor.MiddleCenter
                };
                buttonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 16,
                    alignment = TextAnchor.MiddleCenter
                };
                cardLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 14,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = true
                };
            }
            if (selectionOpen)
            {
                float menuWidth = Mathf.Min(760f, Screen.width - 32f);
                float menuHeight = Mathf.Min(520f, Screen.height - 32f);
                float menuX = (Screen.width - menuWidth) * 0.5f;
                float menuY = (Screen.height - menuHeight) * 0.5f;
                GUI.Box(new Rect(menuX, menuY, menuWidth, menuHeight),
                    "BUILDING PARTS", panelStyle);
                GUI.Label(new Rect(menuX + 24f, menuY + 42f, menuWidth - 48f, 32f),
                    "Select a part to start placing it", labelStyle);
                string[] categoryNames = { "Structures", "Bedroom", "Household" };
                float tabWidth = (menuWidth - 60f) / categoryNames.Length;
                for (int category = 0; category < categoryNames.Length; category++)
                {
                    Color previousBackground = GUI.backgroundColor;
                    GUI.backgroundColor = category == selectedCategory
                        ? new Color(0.45f, 0.85f, 0.55f) : Color.white;
                    bool chosen = GUI.Button(new Rect(menuX + 24f + category * tabWidth,
                        menuY + 78f, tabWidth - 6f, 36f), categoryNames[category], buttonStyle);
                    GUI.backgroundColor = previousBackground;
                    if (!chosen) continue;
                    selectedCategory = category;
                    menuScroll = Vector2.zero;
                }
                var visible = new List<int>();
                for (int i = CategoryStart(selectedCategory); i < CategoryEnd(selectedCategory); i++)
                    if (parts[i] != null && !IsHiddenPart(parts[i].name)) visible.Add(i);
                int columns = menuWidth >= 600f ? 3 : 2;
                int rows = (visible.Count + columns - 1) / columns;
                float rowStep = 156f;
                Rect viewport = new Rect(menuX + 18f, menuY + 124f,
                    menuWidth - 36f, menuHeight - 178f);
                float contentWidth = viewport.width - 22f;
                menuScroll = GUI.BeginScrollView(viewport, menuScroll,
                    new Rect(0f, 0f, contentWidth,
                        Mathf.Max(viewport.height, rows * rowStep)));
                float buttonWidth = (contentWidth - (columns - 1) * 12f) / columns;
                for (int visibleIndex = 0; visibleIndex < visible.Count; visibleIndex++)
                {
                    int i = visible[visibleIndex];
                    int column = visibleIndex % columns;
                    int row = visibleIndex / columns;
                    Color previousBackground = GUI.backgroundColor;
                    GUI.backgroundColor = i == selectedIndex
                        ? new Color(0.45f, 0.85f, 0.55f) : Color.white;
                    Rect card = new Rect(column * (buttonWidth + 12f),
                        row * rowStep, buttonWidth, rowStep - 6f);
                    bool chosen = GUI.Button(card, GUIContent.none, buttonStyle);
                    GUI.backgroundColor = previousBackground;
                    if (card.yMax >= menuScroll.y && card.y <= menuScroll.y + viewport.height)
                    {
                        Texture thumbnail = GetMenuPreview(i);
                        if (thumbnail != null) GUI.DrawTexture(new Rect(card.x + 6f, card.y + 5f,
                            card.width - 12f, 106f), thumbnail, ScaleMode.ScaleToFit);
                        GUI.Label(new Rect(card.x + 4f, card.y + 111f, card.width - 8f, 36f),
                            DisplayName(parts[i].name), cardLabelStyle);
                    }
                    if (!chosen) continue;
                    GUI.EndScrollView();
                    SelectPart(i);
                    SetSelectionOpen(false);
                    return;
                }
                GUI.EndScrollView();
                GUI.Label(new Rect(menuX + 24f, menuY + menuHeight - 48f,
                    menuWidth - 48f, 32f), "Tab: Close menu    B / Esc: Exit build mode",
                    labelStyle);
                return;
            }
            float width = Mathf.Min(620f, Screen.width - 24f);
            GUI.Box(new Rect(12f, 12f, width, 282f), "BUILD MODE", panelStyle);
            string partName = parts[selectedIndex] != null
                ? DisplayName(parts[selectedIndex].name) : "Missing part";
            float textWidth = width - 32f;
            GUI.Label(new Rect(28f, 52f, textWidth, 30f),
                "Part " + VisiblePartNumber(selectedIndex) + "/"
                + VisiblePartCount() + ": " + partName, labelStyle);
            GUI.Label(new Rect(28f, 86f, textWidth, 30f),
                "Tab: Open part selection", labelStyle);
            GUI.Label(new Rect(28f, 120f, textWidth, 30f),
                "Q / E: Rotate left / right (15 degrees)", labelStyle);
            GUI.Label(new Rect(28f, 154f, textWidth, 30f), placementStatus, labelStyle);
            GUI.Label(new Rect(28f, 188f, textWidth, 30f),
                "Left click: Build    Right click: Demolish", labelStyle);
            GUI.Label(new Rect(28f, 222f, textWidth, 30f),
                "G: Furniture snap " + (furnitureSnapEnabled ? "ON" : "OFF"), labelStyle);
            GUI.Label(new Rect(28f, 256f, textWidth, 30f),
                "B / Esc: Exit build mode", labelStyle);
            GUI.Label(new Rect(Screen.width / 2f - 16f,
                Screen.height / 2f - 18f, 32f, 36f), "+", crosshairStyle);
        }
    }
}
