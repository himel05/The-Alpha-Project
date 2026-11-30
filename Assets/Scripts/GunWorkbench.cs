using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    // A built gun workbench (building part "Workbench", Structures tab of build mode).
    // BuildingPlacedPart.Start adds this component to placed and restored workbenches.
    // Walk up to it and press E: GunWorkbenchWindow opens.
    public sealed class GunWorkbench : MonoBehaviour
    {
        public const string PartName = "Workbench";
        private const string ResourcePath = "Workbench/Workbench";
        public static readonly List<GunWorkbench> Active = new List<GunWorkbench>();
        private static GameObject prefab;
        private static bool prefabLoaded;
        private Renderer[] renderers;

        // Building-mode template: Assets/Resources/Workbench/Workbench.prefab (POLY Lite Survival SM_Workbench).
        public static GameObject LoadPrefab()
        {
            if (!prefabLoaded)
            {
                prefabLoaded = true;
                prefab = Resources.Load<GameObject>(ResourcePath);
                if (prefab == null) Debug.LogWarning("Gun workbench prefab missing: Resources/" + ResourcePath);
            }
            return prefab;
        }

        public Vector3 Center
        {
            get
            {
                if (renderers == null || renderers.Length == 0) renderers = GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0 || renderers[0] == null) return transform.position + Vector3.up * .9f;
                Bounds bounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    if (renderers[i] != null) bounds.Encapsulate(renderers[i].bounds);
                return bounds.center;
            }
        }

        private void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
        private void OnDisable() { Active.Remove(this); }
    }

    // Gun mod window opened at a workbench. The selected gun is shown in 3D in the middle of the
    // screen: right drag turns it, the wheel zooms, left click on a marker (barrel, magazine, grip)
    // picks the part to mod. Each part has 3 tiers paid with Scrap (and Wood for the grip).
    // Mod tiers live in PrototypeWeapon (saved with the game). Styled like LoadoutWindow / CyberHud.
    // Created automatically on scene load, no scene edits.
    [DefaultExecutionOrder(-45)]
    public sealed class GunWorkbenchWindow : MonoBehaviour
    {
        public static GunWorkbenchWindow Instance { get; private set; }
        // True while open, and until the mouse button / key that closed it is released.
        public static bool IsOpen => Instance != null && (Instance.open || Instance.holdAfterClose);

        public static bool CloseIfOpen()
        {
            if (Instance == null || !Instance.open) return false;
            Instance.SetOpen(false);
            return true;
        }

        private const float UseRange = 2.8f;
        private const int Layer = 31;
        private static readonly Vector3 StudioPosition = new Vector3(0f, -12000f, 0f);

        // Cost per part (row: Barrel, Magazine, Grip) and tier (column: tier 1, 2, 3).
        // First-pass values chosen by Claude, not set by the user.
        private static readonly int[,] ScrapCost = { { 4, 8, 12 }, { 3, 6, 10 }, { 2, 4, 7 } };
        private static readonly int[,] WoodCost = { { 0, 0, 0 }, { 0, 2, 4 }, { 2, 3, 5 } };

        private static readonly Color Cyan = new Color(.28f, .93f, 1f);
        private static readonly Color Green = new Color(.36f, 1f, .48f);
        private static readonly Color Amber = new Color(1f, .7f, .18f);
        private static readonly Color Danger = new Color(1f, .22f, .3f);
        private static readonly Color Slate = new Color(.27f, .35f, .44f);
        private static readonly Color Ink = new Color(.02f, .06f, .05f);
        private static readonly Color Panel = new Color(.015f, .045f, .05f, .93f);

        private PrototypeWeapon weapon;
        private PrototypeInventory inventory;
        private FirstPersonController controller;
        private float nextLookup;
        private GunWorkbench nearBench;
        private GunWorkbench openBench;

        private bool open;
        private bool holdAfterClose;
        private int closedFrame;
        private bool previousBuildingMode;
        private CursorLockMode previousCursorLock;
        private bool previousCursorVisible;
        private float previousTimeScale = 1f;
        private float openedAt;

        private int selectedWeapon = -1;
        private int selectedPart;
        private int hoverPart = -1;
        private float yaw = -25f, pitch = 12f, zoom = 1f;
        private bool rotating;
        private string notice;
        private float noticeUntil;
        private Color noticeColor = Green;

        // 3D view
        private GameObject studio;
        private Transform pivot;
        private Camera viewCamera;
        private RenderTexture viewTexture;
        private GameObject gunModel;
        private int modelWeapon = -1;
        private readonly List<GameObject> attachments = new List<GameObject>();
        private readonly Vector3[] hotspots = new Vector3[PrototypeWeapon.ModPartCount];
        private Vector3 muzzlePoint;
        private float gunHeight = .2f;
        private bool gunIsPistol;
        private Rect viewRect;

        private readonly ModelPreviewCache thumbnails = new ModelPreviewCache();
        private Texture2D scanlines;
        private Font monoFont;
        private GUIStyle text, textCenter, small, smallCenter, smallRight, mono, monoRight, title, prompt;
        private int styleSize = -1;
        private float k = 1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Instance != null) { Instance.ForceClose(); return; }
            GameObject host = new GameObject("Gun Workbench Window");
            DontDestroyOnLoad(host);
            host.AddComponent<GunWorkbenchWindow>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            scanlines = new Texture2D(1, 3, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            scanlines.SetPixels(new[] { Color.clear, Color.clear, Color.white });
            scanlines.Apply();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            thumbnails.Dispose();
            ReleaseView();
            if (studio != null) Destroy(studio);
        }

        private void ForceClose()
        {
            // A new scene brings a new player: drop references and never restore stale state.
            if (open && Time.timeScale <= 0f) Time.timeScale = previousTimeScale;
            open = false;
            holdAfterClose = false;
            rotating = false;
            weapon = null;
            inventory = null;
            controller = null;
            nearBench = null;
            openBench = null;
            thumbnails.Dispose();
            ClearModel();
            if (viewCamera != null) viewCamera.enabled = false;
        }

        // ------------------------------------------------------------------ update

        private void Update()
        {
            if (Time.unscaledTime >= nextLookup && weapon == null)
            {
                nextLookup = Time.unscaledTime + 1f;
                weapon = FindAnyObjectByType<PrototypeWeapon>();
                inventory = weapon != null ? weapon.GetComponent<PrototypeInventory>() : null;
                controller = weapon != null ? weapon.GetComponent<FirstPersonController>() : null;
            }

            Mouse mouse = Mouse.current;
            Keyboard keyboard = Keyboard.current;
            if (holdAfterClose && Time.frameCount > closedFrame + 1
                && (mouse == null || (!mouse.leftButton.isPressed && !mouse.rightButton.isPressed))
                && (keyboard == null || !keyboard.eKey.isPressed))
                holdAfterClose = false;
            if (keyboard == null) return;

            if (open)
            {
                thumbnails.RenderPending();
                if (weapon == null || weapon.IsInVehicle || openBench == null || !openBench.isActiveAndEnabled)
                {
                    SetOpen(false);
                    return;
                }
                if (keyboard.eKey.wasPressedThisFrame || keyboard.tabKey.wasPressedThisFrame
                    || (GameMenu.Instance == null && keyboard.escapeKey.wasPressedThisFrame))
                {
                    SetOpen(false);
                    return;
                }
                if (keyboard.digit1Key.wasPressedThisFrame) SelectPart(0);
                else if (keyboard.digit2Key.wasPressedThisFrame) SelectPart(1);
                else if (keyboard.digit3Key.wasPressedThisFrame) SelectPart(2);
                if (!rotating) yaw += Time.unscaledDeltaTime * 6f; // slow idle turn
                UpdateView();
                return;
            }

            nearBench = CanOpen() ? FindBench() : null;
            if (nearBench != null && keyboard.eKey.wasPressedThisFrame) SetOpen(true);
        }

        private bool CanOpen()
        {
            if (weapon == null || controller == null || weapon.SlotCount == 0 || weapon.IsInVehicle) return false;
            if (holdAfterClose || GameMenu.IsBlockingGameplay || SettlementArrivalIntro.IsPlaying) return false;
            if (CyberHud.WheelOpen || NpcDialogue.IsOpen || Time.timeScale <= 0f) return false;
            if (controller.BuildingMode || controller.IsInVehicle || !controller.isActiveAndEnabled) return false;
            if (inventory != null && inventory.IsOpen) return false;
            return GunWorkbench.Active.Count > 0;
        }

        // Nearest workbench within reach that the player is roughly facing.
        private GunWorkbench FindBench()
        {
            Vector3 player = weapon.transform.position;
            Vector3 look = controller.ViewRotation * Vector3.forward;
            look.y = 0f;
            GunWorkbench best = null;
            float bestDistance = UseRange * UseRange;
            foreach (GunWorkbench bench in GunWorkbench.Active)
            {
                if (bench == null || !bench.isActiveAndEnabled) continue;
                Vector3 offset = bench.Center - player;
                offset.y = 0f;
                float distance = offset.sqrMagnitude;
                if (distance >= bestDistance) continue;
                if (distance > .36f && look.sqrMagnitude > .001f && Vector3.Angle(look, offset) > 65f) continue;
                bestDistance = distance;
                best = bench;
            }
            return best;
        }

        private void SetOpen(bool value)
        {
            if (open == value) return;
            open = value;
            if (open)
            {
                openBench = nearBench;
                previousBuildingMode = controller != null && controller.BuildingMode;
                previousCursorLock = Cursor.lockState;
                previousCursorVisible = Cursor.visible;
                previousTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
                if (controller != null) controller.BuildingMode = true;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Time.timeScale = 0f;
                openedAt = Time.unscaledTime;
                rotating = false;
                hoverPart = -1;
                yaw = -25f; pitch = 12f; zoom = 1f;
                int start = weapon.HasEquippedWeapon && weapon.IsSlotOwned(weapon.ActiveSlot) ? weapon.ActiveSlot : -1;
                if (start < 0)
                    for (int i = 0; i < weapon.SlotCount; i++)
                        if (weapon.IsSlotOwned(i)) { start = i; break; }
                SelectWeapon(start);
                GameplayFeedback.Sound("EquipRifle", weapon.transform.position, true);
            }
            else
            {
                if (controller != null) controller.BuildingMode = previousBuildingMode;
                Time.timeScale = previousTimeScale;
                Cursor.lockState = previousCursorLock;
                Cursor.visible = previousCursorVisible;
                rotating = false;
                holdAfterClose = true;
                closedFrame = Time.frameCount;
                openBench = null;
                ClearModel();
                if (viewCamera != null) viewCamera.enabled = false;
                ReleaseView();
            }
        }

        private void OnDisable()
        {
            if (open) SetOpen(false);
        }

        private void SelectWeapon(int index)
        {
            selectedWeapon = index;
            if (index < 0) { ClearModel(); return; }
            BuildModel(index);
        }

        private void SelectPart(int part)
        {
            selectedPart = Mathf.Clamp(part, 0, PrototypeWeapon.ModPartCount - 1);
        }

        private void Notice(string message, Color color)
        {
            notice = message;
            noticeColor = color;
            noticeUntil = Time.unscaledTime + 2.6f;
        }

        // ------------------------------------------------------------------ mods

        private static string PartName(int part)
        {
            switch (part)
            {
                case 0: return GameLanguage.T("총열 · 총구", "BARREL");
                case 1: return GameLanguage.T("탄창", "MAGAZINE");
                default: return GameLanguage.T("손잡이 · 개머리판", "GRIP & STOCK");
            }
        }

        private static string PartShort(int part)
        {
            switch (part)
            {
                case 0: return GameLanguage.T("총열", "BARREL");
                case 1: return GameLanguage.T("탄창", "MAG");
                default: return GameLanguage.T("손잡이", "GRIP");
            }
        }

        private static string PartEffect(int part, int level)
        {
            level = Mathf.Clamp(level, 0, PrototypeWeapon.MaxModLevel);
            switch (part)
            {
                case 0: return GameLanguage.T("피해량 +", "Damage +")
                    + Mathf.RoundToInt(PrototypeWeapon.BarrelDamageBonus[level] * 100f) + "%";
                case 1: return GameLanguage.T("장탄수 +", "Magazine +")
                    + Mathf.RoundToInt(PrototypeWeapon.MagazineCapacityBonus[level] * 100f) + "%";
                default: return GameLanguage.T("재장전 시간 -", "Reload time -")
                    + Mathf.RoundToInt(PrototypeWeapon.GripReloadCut[level] * 100f) + "%";
            }
        }

        private static string PartDescription(int part)
        {
            switch (part)
            {
                case 0: return GameLanguage.T("총열을 다듬고 소염기·소음기를 달아 한 발의 위력을 높입니다.",
                    "Reworked barrel and muzzle device: every shot hits harder.");
                case 1: return GameLanguage.T("고철로 탄창을 늘려 재장전 없이 더 오래 쏩니다.",
                    "Extended magazine welded from scrap: more shots before reloading.");
                default: return GameLanguage.T("손잡이와 개머리판을 손봐 탄창 교체가 빨라집니다.",
                    "Reworked grip and stock: faster magazine changes.");
            }
        }

        private PrototypeWeapon.ModPart Part(int part) => (PrototypeWeapon.ModPart)Mathf.Clamp(part, 0, PrototypeWeapon.ModPartCount - 1);

        private void TryUpgrade(int index, int part)
        {
            if (index < 0 || !weapon.IsSlotOwned(index)) return;
            int level = weapon.ModLevel(index, Part(part));
            if (level >= PrototypeWeapon.MaxModLevel)
            {
                Notice(GameLanguage.T("이미 최대 단계입니다", "Already at the top tier"), Amber);
                return;
            }
            if (inventory == null)
            {
                Notice(GameLanguage.T("인벤토리를 찾을 수 없습니다", "Inventory unavailable"), Danger);
                return;
            }
            int scrap = ScrapCost[part, level];
            int wood = WoodCost[part, level];
            int haveScrap = inventory.Count(PrototypeInventory.ItemType.Scrap);
            int haveWood = inventory.Count(PrototypeInventory.ItemType.Wood);
            if (haveScrap < scrap || haveWood < wood)
            {
                string need = GameLanguage.T("자재 부족: 고철 ", "Not enough materials: Scrap ") + haveScrap + "/" + scrap;
                if (wood > 0) need += GameLanguage.T(", 나무 ", ", Wood ") + haveWood + "/" + wood;
                Notice(need, Danger);
                GameplayFeedback.Sound("DryFire", weapon.transform.position, true);
                return;
            }
            int takenScrap = scrap > 0 ? inventory.Take(PrototypeInventory.ItemType.Scrap, scrap) : 0;
            int takenWood = wood > 0 ? inventory.Take(PrototypeInventory.ItemType.Wood, wood) : 0;
            if (takenScrap != scrap || takenWood != wood)
            {
                // Should not happen after the count check; give back whatever was taken.
                if (takenScrap > 0) inventory.Add(PrototypeInventory.ItemType.Scrap, takenScrap);
                if (takenWood > 0) inventory.Add(PrototypeInventory.ItemType.Wood, takenWood);
                Notice(GameLanguage.T("자재를 꺼내지 못했습니다", "Could not take the materials"), Danger);
                return;
            }
            if (!weapon.SetModLevel(index, Part(part), level + 1))
            {
                if (takenScrap > 0) inventory.Add(PrototypeInventory.ItemType.Scrap, takenScrap);
                if (takenWood > 0) inventory.Add(PrototypeInventory.ItemType.Wood, takenWood);
                return;
            }
            string used = GameLanguage.T("고철 ", "Scrap ") + scrap + (wood > 0 ? GameLanguage.T(", 나무 ", ", Wood ") + wood : "");
            Notice(weapon.SlotName(index) + " · " + PartName(part) + " " + (level + 1)
                + GameLanguage.T("단계 개조 완료 (" + used + " 사용)", " installed (used " + used + ")"), Green);
            GameplayFeedback.Sound(weapon.SlotTwoHanded(index) ? "ReadyRifle" : "ReadyPistol", weapon.transform.position, true);
            BuildAttachments();
        }

        // ------------------------------------------------------------------ 3D view

        private void EnsureStudio()
        {
            if (studio != null) return;
            studio = new GameObject("Gun Workbench Studio");
            studio.transform.SetParent(transform, false);
            studio.transform.position = StudioPosition;
            pivot = new GameObject("Turntable") { layer = Layer }.transform;
            pivot.SetParent(studio.transform, false);

            var cameraObject = new GameObject("Workbench Camera");
            cameraObject.transform.SetParent(studio.transform, false);
            viewCamera = cameraObject.AddComponent<Camera>();
            viewCamera.enabled = false;
            viewCamera.fieldOfView = 26f;
            viewCamera.nearClipPlane = .05f;
            viewCamera.farClipPlane = 12f;
            viewCamera.cullingMask = 1 << Layer;
            viewCamera.clearFlags = CameraClearFlags.SolidColor;
            viewCamera.backgroundColor = new Color(.02f, .055f, .065f, 1f);
            viewCamera.allowHDR = false;
            viewCamera.useOcclusionCulling = false;
            viewCamera.depth = -50f;
            var data = cameraObject.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            data.volumeLayerMask = 0;

            // Point lights only: a directional light here could become the scene's main light.
            AddLight("Key", new Vector3(1.4f, 1.1f, -.6f), new Color(1f, .93f, .85f), 3.2f);
            AddLight("Fill", new Vector3(1.2f, -.4f, 1.2f), new Color(.45f, .85f, 1f), 1.6f);
            AddLight("Rim", new Vector3(-1.4f, .8f, .2f), new Color(.3f, 1f, .9f), 2.2f);
        }

        private void AddLight(string name, Vector3 position, Color color, float intensity)
        {
            var lightObject = new GameObject(name + " Light");
            lightObject.transform.SetParent(studio.transform, false);
            lightObject.transform.localPosition = position;
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 5f;
            light.color = color;
            light.intensity = intensity;
            light.cullingMask = 1 << Layer;
            light.shadows = LightShadows.None;
        }

        private void ReleaseView()
        {
            if (viewCamera != null) viewCamera.targetTexture = null;
            if (viewTexture != null)
            {
                viewTexture.Release();
                Destroy(viewTexture);
                viewTexture = null;
            }
        }

        private void ClearModel()
        {
            foreach (GameObject attachment in attachments)
                if (attachment != null) Destroy(attachment);
            attachments.Clear();
            if (gunModel != null) Destroy(gunModel);
            gunModel = null;
            modelWeapon = -1;
        }

        private void BuildModel(int index)
        {
            ClearModel();
            GameObject source = weapon != null ? weapon.SlotPreviewModel(index) : null;
            if (source == null) return;
            EnsureStudio();
            modelWeapon = index;
            gunIsPistol = !weapon.SlotTwoHanded(index);

            gunModel = new GameObject("Workbench Gun") { layer = Layer };
            gunModel.transform.SetParent(pivot, false);
            CopyGeometry(source.transform, gunModel.transform, true);
            if (!TryLocalBounds(gunModel.transform, out Bounds bounds))
            {
                ClearModel();
                return;
            }

            // Gun frame in model space: forward = longest axis, towards the muzzle; up = the taller
            // remaining axis, towards the barrel (barrels sit above grip and magazine).
            Transform muzzle = weapon.SlotPreviewMuzzle(index);
            bool haveMuzzle = muzzle != null && muzzle.IsChildOf(source.transform);
            Vector3 muzzleLocal = haveMuzzle ? source.transform.InverseTransformPoint(muzzle.position) : bounds.center;
            Vector3 toMuzzle = muzzleLocal - bounds.center;
            Vector3 size = bounds.size;
            int forwardAxis = LongestAxis(size);
            int a = (forwardAxis + 1) % 3, b = (forwardAxis + 2) % 3;
            int upAxis = size[a] >= size[b] ? a : b;
            float forwardSign = haveMuzzle && Mathf.Abs(toMuzzle[forwardAxis]) > 1e-4f ? Mathf.Sign(toMuzzle[forwardAxis]) : 1f;
            float upSign = haveMuzzle && Mathf.Abs(toMuzzle[upAxis]) > 1e-4f ? Mathf.Sign(toMuzzle[upAxis]) : 1f;
            Quaternion align = Quaternion.Inverse(Quaternion.LookRotation(Axis(forwardAxis) * forwardSign, Axis(upAxis) * upSign));
            float scale = 1f / Mathf.Max(.001f, size[forwardAxis]); // gun length = 1 unit
            gunModel.transform.localRotation = align;
            gunModel.transform.localScale = Vector3.one * scale;
            gunModel.transform.localPosition = -(align * bounds.center) * scale;
            gunHeight = Mathf.Max(.05f, size[upAxis] * scale);

            // Part markers in turntable space (gun runs from z = -0.5 at the stock to +0.5 at the muzzle).
            muzzlePoint = haveMuzzle ? align * toMuzzle * scale : new Vector3(0f, gunHeight * .25f, .5f);
            muzzlePoint.z = Mathf.Max(muzzlePoint.z, .3f);
            float h = gunHeight;
            hotspots[0] = muzzlePoint + Vector3.back * .04f;
            hotspots[1] = gunIsPistol ? new Vector3(0f, -h * .42f, -.5f + .2f) : new Vector3(0f, -h * .3f, .05f);
            hotspots[2] = gunIsPistol ? new Vector3(0f, -h * .08f, -.5f + .1f) : new Vector3(0f, -h * .05f, -.5f + .12f);
            BuildAttachments();
        }

        // Mod parts visible on the gun: muzzle brake (barrel 1-2), suppressor-style barrel extension
        // (barrel 3), extended magazine (magazine 2+), vertical fore grip on long guns (grip 1+).
        private void BuildAttachments()
        {
            foreach (GameObject attachment in attachments)
                if (attachment != null) Destroy(attachment);
            attachments.Clear();
            if (gunModel == null || modelWeapon < 0 || weapon == null) return;
            int barrel = weapon.ModLevel(modelWeapon, PrototypeWeapon.ModPart.Barrel);
            int magazine = weapon.ModLevel(modelWeapon, PrototypeWeapon.ModPart.Magazine);
            int grip = weapon.ModLevel(modelWeapon, PrototypeWeapon.ModPart.Grip);
            float h = gunHeight;
            if (barrel >= 3)
            {
                float length = gunIsPistol ? .32f : .2f;
                AddAttachment("Att_Suppressor", muzzlePoint + Vector3.forward * (length * .5f - .01f), Vector3.forward, length);
            }
            else if (barrel >= 1)
            {
                float length = gunIsPistol ? .14f : .08f;
                AddAttachment("Att_Compensator", muzzlePoint + Vector3.forward * (length * .5f - .005f), Vector3.forward, length);
            }
            if (magazine >= 2 && !gunIsPistol)
            {
                float length = h * (magazine >= 3 ? .95f : .75f);
                AddAttachment("Att_Magazine", hotspots[1] + Vector3.down * (length * .3f), new Vector3(0f, -1f, .25f), length);
            }
            if (grip >= 1 && !gunIsPistol)
            {
                float length = h * .5f;
                Vector3 top = new Vector3(0f, muzzlePoint.y - h * .12f, Mathf.Lerp(.05f, muzzlePoint.z, .55f));
                AddAttachment("Att_Grip", top + Vector3.down * (length * .5f), Vector3.down, length);
            }
        }

        private void AddAttachment(string resource, Vector3 centre, Vector3 direction, float length)
        {
            GameObject source = Resources.Load<GameObject>("Workbench/" + resource);
            if (source == null || pivot == null) return;
            var holder = new GameObject(resource) { layer = Layer };
            holder.transform.SetParent(pivot, false);
            CopyGeometry(source.transform, holder.transform, true);
            Transform geometry = holder.transform.GetChild(0);
            if (!TryLocalBounds(geometry, out Bounds bounds))
            {
                Destroy(holder);
                return;
            }
            int longest = LongestAxis(bounds.size);
            float scale = length / Mathf.Max(1e-4f, bounds.size[longest]);
            geometry.localRotation = Quaternion.FromToRotation(Axis(longest), direction.normalized);
            geometry.localScale = Vector3.one * scale;
            geometry.localPosition = centre - geometry.localRotation * (bounds.center * scale);
            attachments.Add(holder);
        }

        private void UpdateView()
        {
            if (viewCamera == null || pivot == null) return;
            bool show = gunModel != null && viewRect.width > 8f && viewRect.height > 8f;
            if (!show)
            {
                viewCamera.enabled = false;
                return;
            }
            int width = Mathf.Clamp(Mathf.RoundToInt(viewRect.width), 64, 2048);
            int height = Mathf.Clamp(Mathf.RoundToInt(viewRect.height), 64, 2048);
            if (viewTexture == null || viewTexture.width != width || viewTexture.height != height)
            {
                ReleaseView();
                viewTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = "Gun Workbench View",
                    antiAliasing = 2
                };
                viewTexture.Create();
            }
            pitch = Mathf.Clamp(pitch, -70f, 70f);
            zoom = Mathf.Clamp(zoom, .55f, 1.8f);
            pivot.localRotation = Quaternion.Euler(pitch, yaw, 0f);
            float aspect = width / (float)height;
            viewCamera.aspect = aspect;
            float halfVertical = viewCamera.fieldOfView * .5f * Mathf.Deg2Rad;
            float halfHorizontal = Mathf.Atan(Mathf.Tan(halfVertical) * aspect);
            float fit = Mathf.Min(Mathf.Tan(halfHorizontal), Mathf.Tan(halfVertical) * 1.9f);
            float distance = .62f / Mathf.Max(.05f, fit) / zoom;
            viewCamera.transform.localPosition = new Vector3(distance, 0f, 0f);
            viewCamera.transform.LookAt(pivot.position);
            viewCamera.targetTexture = viewTexture;
            viewCamera.enabled = true;
        }

        private static void CopyGeometry(Transform source, Transform parent, bool root)
        {
            var copy = new GameObject(source.name) { layer = Layer };
            copy.transform.SetParent(parent, false);
            if (!root)
            {
                copy.transform.localPosition = source.localPosition;
                copy.transform.localRotation = source.localRotation;
                copy.transform.localScale = source.localScale;
            }
            MeshFilter filter = source.GetComponent<MeshFilter>();
            MeshRenderer renderer = source.GetComponent<MeshRenderer>();
            if (filter != null && filter.sharedMesh != null && renderer != null && renderer.enabled
                && source.name != "Muzzle")
            {
                copy.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                MeshRenderer output = copy.AddComponent<MeshRenderer>();
                output.sharedMaterials = renderer.sharedMaterials;
                output.shadowCastingMode = ShadowCastingMode.Off;
                output.receiveShadows = false;
                output.lightProbeUsage = LightProbeUsage.Off;
                output.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
            foreach (Transform child in source)
                if (child.gameObject.activeSelf && !child.name.StartsWith("Muzzle Flash"))
                    CopyGeometry(child, copy.transform, false);
        }

        // Bounds of every mesh under root, in root's local space.
        private static bool TryLocalBounds(Transform root, out Bounds bounds)
        {
            bounds = new Bounds();
            bool found = false;
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds mesh = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mesh.center + Vector3.Scale(mesh.extents, new Vector3(
                        (i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 local = root.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    if (!found) { bounds = new Bounds(local, Vector3.zero); found = true; }
                    else bounds.Encapsulate(local);
                }
            }
            return found && bounds.size.sqrMagnitude > 1e-10f;
        }

        private static int LongestAxis(Vector3 size) =>
            size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;

        private static Vector3 Axis(int axis) => axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;

        // ------------------------------------------------------------------ drawing helpers

        private void EnsureStyles()
        {
            int size = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 50f * GameMenu.HudScale), 11, 40);
            if (text != null && size == styleSize) return;
            styleSize = size;
            k = size / 22f;
            if (monoFont == null)
                monoFont = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Lucida Console", "Courier New" }, 16);
            // Korean text uses the default skin font, which has Hangul fallback.
            text = new GUIStyle(GUI.skin.label)
            {
                fontSize = size, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow,
                wordWrap = false, padding = new RectOffset(0, 0, 0, 0), alignment = TextAnchor.MiddleLeft
            };
            text.normal.textColor = Color.white;
            textCenter = new GUIStyle(text) { alignment = TextAnchor.MiddleCenter };
            small = new GUIStyle(text) { fontSize = Mathf.RoundToInt(size * .72f), fontStyle = FontStyle.Normal };
            smallCenter = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
            smallRight = new GUIStyle(small) { alignment = TextAnchor.MiddleRight };
            title = new GUIStyle(text) { fontSize = Mathf.RoundToInt(size * 1.45f) };
            mono = new GUIStyle(text) { font = monoFont };
            monoRight = new GUIStyle(mono) { alignment = TextAnchor.MiddleRight };
            prompt = new GUIStyle(text) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(size * .9f) };
        }

        private static void Fill(Rect r, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
        }

        private static void Outline(Rect r, Color c, float t)
        {
            Fill(new Rect(r.x, r.y, r.width, t), c);
            Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
            Fill(new Rect(r.x, r.y + t, t, r.height - t * 2f), c);
            Fill(new Rect(r.xMax - t, r.y + t, t, r.height - t * 2f), c);
        }

        private void Frame(Rect r, Color c, float strength)
        {
            float t = Mathf.Max(1f, 1.5f * k);
            for (int i = 3; i >= 1; i--)
            {
                float g = i * 2f * k;
                Outline(new Rect(r.x - g, r.y - g, r.width + g * 2f, r.height + g * 2f),
                    new Color(c.r, c.g, c.b, .06f * strength), t);
            }
            Outline(r, new Color(c.r, c.g, c.b, .85f * strength), t);
            float notch = 14f * k;
            Fill(new Rect(r.x, r.y, notch, t * 2.5f), new Color(c.r, c.g, c.b, strength));
            Fill(new Rect(r.x, r.y, t * 2.5f, notch), new Color(c.r, c.g, c.b, strength));
            Fill(new Rect(r.xMax - notch, r.yMax - t * 2.5f, notch, t * 2.5f), new Color(c.r, c.g, c.b, strength));
            Fill(new Rect(r.xMax - t * 2.5f, r.yMax - notch, t * 2.5f, notch), new Color(c.r, c.g, c.b, strength));
        }

        private void Label(Rect r, string value, GUIStyle style, Color c)
        {
            GUI.color = new Color(c.r * .5f, c.g * .5f, c.b * .5f, .5f * c.a);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), value, style);
            GUI.color = c;
            GUI.Label(r, value, style);
        }

        private void Scanlines(Rect r, float alpha)
        {
            GUI.color = new Color(0f, 0f, 0f, alpha);
            float scroll = Time.unscaledTime * .5f;
            GUI.DrawTextureWithTexCoords(r, scanlines, new Rect(0f, scroll, 1f, r.height / 3f));
        }

        private void Pips(Rect r, int level, Color on)
        {
            float gap = 4f * k;
            float w = (r.width - gap * (PrototypeWeapon.MaxModLevel - 1)) / PrototypeWeapon.MaxModLevel;
            for (int i = 0; i < PrototypeWeapon.MaxModLevel; i++)
            {
                Rect pip = new Rect(r.x + i * (w + gap), r.y, w, r.height);
                Fill(pip, i < level ? on : new Color(Slate.r, Slate.g, Slate.b, .45f));
            }
        }

        private bool Button(Rect r, string label, Color c, bool enabled, Event e)
        {
            bool hovered = enabled && r.Contains(e.mousePosition);
            Fill(r, hovered ? new Color(c.r, c.g, c.b, .28f) : new Color(0f, 0f, 0f, .35f));
            Outline(r, enabled ? c * (hovered ? 1f : .8f) : Slate, Mathf.Max(1f, 1.5f * k));
            Label(r, label, textCenter, enabled ? c : Slate * 1.6f);
            if (enabled && e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                e.Use();
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ OnGUI

        private void OnGUI()
        {
            if (!open)
            {
                DrawPrompt();
                return;
            }
            if (weapon == null) return;
            GUI.depth = -6;
            EnsureStyles();
            Color previous = GUI.color;
            Event e = Event.current;
            float appear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Time.unscaledTime - openedAt) / .14f));

            Fill(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, .02f, .02f, .62f * appear));
            Scanlines(new Rect(0f, 0f, Screen.width, Screen.height), .14f * appear);

            float w = Mathf.Min(Screen.width - 32f, 1340f * k);
            float h = Mathf.Min(Screen.height - 32f, 740f * k);
            Rect win = new Rect((Screen.width - w) * .5f, (Screen.height - h) * .5f + (1f - appear) * 18f, w, h);
            Fill(win, Panel);
            Scanlines(win, .22f);
            Frame(win, Cyan, appear);

            float pad = 20f * k;
            float lineH = 30f * k;
            Rect header = new Rect(win.x + pad, win.y + pad * .6f, win.width - pad * 2f, lineH * 1.5f);
            Label(header, GameLanguage.T("총기 작업대", "GUN WORKBENCH"), title, Cyan);
            int scrap = inventory != null ? inventory.Count(PrototypeInventory.ItemType.Scrap) : 0;
            int wood = inventory != null ? inventory.Count(PrototypeInventory.ItemType.Wood) : 0;
            Label(new Rect(header.x + 250f * k, header.y, 520f * k, header.height),
                "// " + GameLanguage.T("고철 ", "SCRAP ") + scrap + "   " + GameLanguage.T("나무 ", "WOOD ") + wood,
                mono, Green * .9f);
            Rect close = new Rect(header.xMax - 130f * k, header.y + 4f * k, 130f * k, header.height - 8f * k);
            if (Button(close, GameLanguage.T("[E] 닫기", "[E] CLOSE"), Cyan, true, e))
            {
                SetOpen(false);
                GUI.color = previous;
                return;
            }
            Fill(new Rect(win.x + pad, header.yMax + 4f * k, win.width - pad * 2f, Mathf.Max(1f, k)), Cyan * .45f);

            float top = header.yMax + 16f * k;
            float footerH = lineH * 1.1f;
            float bodyH = win.yMax - pad - footerH - top;
            float listW = (win.width - pad * 4f) * .19f;
            float sideW = (win.width - pad * 4f) * .29f;
            float viewW = win.width - pad * 4f - listW - sideW;
            Rect list = new Rect(win.x + pad, top, listW, bodyH);
            viewRect = new Rect(list.xMax + pad, top, viewW, bodyH);
            Rect side = new Rect(viewRect.xMax + pad, top, sideW, bodyH);

            bool changedWeapon = DrawWeaponList(list, e);
            if (changedWeapon) { GUI.color = previous; return; }
            DrawView(viewRect, e);
            DrawPartPanel(side, e);

            Rect footer = new Rect(win.x + pad, win.yMax - pad - footerH + 6f * k, win.width - pad * 2f, footerH);
            if (Time.unscaledTime < noticeUntil)
                Label(footer, notice, text, noticeColor);
            else
                Label(footer, GameLanguage.T(
                    "우클릭 드래그: 총기 회전   ·   휠: 확대   ·   좌클릭: 개조 부위 선택 (1-3 키)   ·   E / Tab: 닫기",
                    "Right drag: turn the gun   ·   Wheel: zoom   ·   Left click: pick a part (keys 1-3)   ·   E / Tab: close"),
                    small, Green * .85f);
            GUI.color = previous;
        }

        private void DrawPrompt()
        {
            if (nearBench == null || GameMenu.IsBlockingGameplay) return;
            EnsureStyles();
            Color previous = GUI.color;
            float w = 360f * k, h = 40f * k;
            Rect box = new Rect((Screen.width - w) * .5f, Screen.height * .63f, w, h);
            Fill(box, new Color(Ink.r, Ink.g, Ink.b, .78f));
            Outline(box, Cyan * .85f, Mathf.Max(1f, 1.5f * k));
            Label(box, GameLanguage.T("E  총기 작업대 - 총기 개조", "E  Gun Workbench - mod guns"), prompt, Cyan);
            GUI.color = previous;
        }

        private bool DrawWeaponList(Rect area, Event e)
        {
            Label(new Rect(area.x, area.y, area.width, 24f * k), GameLanguage.T("보유 총기", "ARMORY"), small, Cyan * .9f);
            int count = weapon.SlotCount;
            float gap = 10f * k;
            float y0 = area.y + 30f * k;
            float cardH = Mathf.Min(118f * k, (area.yMax - y0 - gap * Mathf.Max(0, count - 1)) / Mathf.Max(1, count));
            for (int i = 0; i < count; i++)
            {
                Rect card = new Rect(area.x, y0 + i * (cardH + gap), area.width, cardH);
                bool owned = weapon.IsSlotOwned(i);
                bool selected = i == selectedWeapon;
                bool hovered = card.Contains(e.mousePosition);
                Fill(card, selected ? new Color(.03f, .13f, .14f, .95f) : owned ? new Color(.02f, .07f, .08f, .9f) : new Color(.03f, .03f, .035f, .9f));
                Frame(card, selected ? Cyan : !owned ? new Color(.2f, .22f, .24f) : hovered ? Cyan * .7f : Slate, selected ? 1f : .7f);
                Rect thumb = new Rect(card.x + 8f * k, card.y + 6f * k, card.width - 16f * k, card.height - 46f * k);
                Texture preview = thumbnails.Get(i, weapon.SlotPreviewModel(i));
                if (preview != null)
                {
                    GUI.color = owned ? Color.white : new Color(.12f, .14f, .16f, .9f);
                    GUI.DrawTexture(thumb, preview, ScaleMode.ScaleToFit);
                }
                Label(new Rect(card.x + 10f * k, card.yMax - 38f * k, card.width - 20f * k, 20f * k),
                    owned ? weapon.SlotName(i) : "???", text, owned ? (selected ? Cyan : Color.white) : new Color(.45f, .5f, .5f));
                if (owned)
                {
                    int total = 0;
                    for (int p = 0; p < PrototypeWeapon.ModPartCount; p++) total += weapon.ModLevel(i, Part(p));
                    Label(new Rect(card.x + 10f * k, card.yMax - 18f * k, card.width - 20f * k, 14f * k),
                        GameLanguage.T("개조 ", "MODS ") + total + "/" + PrototypeWeapon.ModPartCount * PrototypeWeapon.MaxModLevel,
                        small, total > 0 ? Green : Slate * 1.6f);
                }
                else
                    Label(new Rect(card.x + 10f * k, card.yMax - 18f * k, card.width - 20f * k, 14f * k),
                        GameLanguage.T("미발견", "NOT FOUND"), small, new Color(.45f, .5f, .5f));

                if (e.type == EventType.MouseDown && e.button == 0 && hovered)
                {
                    e.Use();
                    if (!owned)
                    {
                        Notice(GameLanguage.T("아직 찾지 못한 총기입니다", "You have not found this gun yet"), Amber);
                        return false;
                    }
                    if (i != selectedWeapon)
                    {
                        SelectWeapon(i);
                        GameplayFeedback.Sound(weapon.SlotTwoHanded(i) ? "EquipRifle" : "EquipPistol", weapon.transform.position, true);
                        return true;
                    }
                }
            }
            return false;
        }

        private void DrawView(Rect area, Event e)
        {
            Fill(area, new Color(.01f, .03f, .035f, .95f));
            if (viewTexture != null && gunModel != null)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(area, viewTexture, ScaleMode.StretchToFill, false);
            }
            // Grid floor lines for the workshop look.
            for (int i = 1; i < 8; i++)
                Fill(new Rect(area.x, area.y + area.height * i / 8f, area.width, 1f), new Color(Cyan.r, Cyan.g, Cyan.b, .04f));
            Scanlines(area, .12f);
            Frame(area, Cyan * .9f, .9f);

            if (selectedWeapon < 0 || gunModel == null)
            {
                Label(area, GameLanguage.T("개조할 총기가 없습니다 - 먼저 총기를 구하세요",
                    "No gun to mod yet - find a gun first"), textCenter, Amber);
                return;
            }
            Label(new Rect(area.x + 14f * k, area.y + 10f * k, area.width - 28f * k, 28f * k),
                weapon.SlotName(selectedWeapon), title, Color.white);

            // Part markers.
            hoverPart = -1;
            Vector2[] screen = new Vector2[PrototypeWeapon.ModPartCount];
            bool[] behind = new bool[PrototypeWeapon.ModPartCount];
            float centreDepth = viewCamera != null ? Vector3.Distance(viewCamera.transform.position, pivot.position) : 1f;
            for (int p = 0; p < PrototypeWeapon.ModPartCount; p++)
            {
                if (viewCamera == null) break;
                Vector3 world = pivot.TransformPoint(hotspots[p]);
                Vector3 viewport = viewCamera.WorldToViewportPoint(world);
                screen[p] = new Vector2(area.x + viewport.x * area.width, area.y + (1f - viewport.y) * area.height);
                behind[p] = viewport.z > centreDepth + .06f;
                if (!rotating && (e.mousePosition - screen[p]).sqrMagnitude < 22f * k * 22f * k) hoverPart = p;
            }
            for (int p = 0; p < PrototypeWeapon.ModPartCount && viewCamera != null; p++)
                DrawMarker(area, screen[p], p, behind[p]);

            Label(new Rect(area.x + 14f * k, area.yMax - 30f * k, area.width - 28f * k, 22f * k),
                GameLanguage.T("우클릭 드래그: 회전 · 휠: 확대 · 마커 클릭: 부위 선택",
                    "Right drag: turn · Wheel: zoom · Click a marker: pick part"), smallCenter, Cyan * .75f);

            // Input on the view.
            bool inside = area.Contains(e.mousePosition);
            if (e.type == EventType.MouseDown && inside)
            {
                if (e.button == 1) { rotating = true; e.Use(); }
                else if (e.button == 0 && hoverPart >= 0)
                {
                    SelectPart(hoverPart);
                    GameplayFeedback.Sound("EquipPistol", weapon.transform.position, true);
                    e.Use();
                }
            }
            else if (e.type == EventType.MouseDrag && rotating)
            {
                yaw += e.delta.x * .45f;
                pitch += e.delta.y * .35f;
                e.Use();
            }
            else if (e.type == EventType.MouseUp && e.button == 1 && rotating)
            {
                rotating = false;
                e.Use();
            }
            else if (e.type == EventType.ScrollWheel && inside)
            {
                zoom *= e.delta.y > 0f ? .92f : 1.08f;
                e.Use();
            }
            if (rotating && Mouse.current != null && !Mouse.current.rightButton.isPressed) rotating = false;
        }

        private void DrawMarker(Rect area, Vector2 point, int part, bool behind)
        {
            if (!area.Contains(point)) return;
            bool selected = part == selectedPart;
            bool hovered = part == hoverPart;
            int level = weapon.ModLevel(selectedWeapon, Part(part));
            Color c = selected ? Amber : hovered ? Cyan : level > 0 ? Green : Cyan * .85f;
            float alpha = behind ? .45f : 1f;
            float pulse = selected ? 1f + .25f * Mathf.Sin(Time.unscaledTime * 6f) : 1f;
            float s = 12f * k * pulse;
            Rect dot = new Rect(point.x - s * .5f, point.y - s * .5f, s, s);
            float ring = s + 10f * k;
            Outline(new Rect(point.x - ring * .5f, point.y - ring * .5f, ring, ring), new Color(c.r, c.g, c.b, .75f * alpha), Mathf.Max(1f, 1.5f * k));
            Fill(dot, new Color(c.r, c.g, c.b, alpha));

            // Leader line and tag.
            float dir = point.x > area.center.x ? 1f : -1f;
            float tagW = 132f * k, tagH = 40f * k;
            Vector2 elbow = new Vector2(point.x + dir * 26f * k, point.y - 26f * k);
            Fill(new Rect(Mathf.Min(point.x, elbow.x), elbow.y, Mathf.Abs(elbow.x - point.x), Mathf.Max(1f, k)), new Color(c.r, c.g, c.b, .7f * alpha));
            Fill(new Rect(point.x - Mathf.Max(1f, k) * .5f, elbow.y, Mathf.Max(1f, k), point.y - elbow.y - ring * .5f), new Color(c.r, c.g, c.b, .7f * alpha));
            Rect tag = new Rect(dir > 0f ? elbow.x : elbow.x - tagW, elbow.y - tagH * .5f, tagW, tagH);
            tag.x = Mathf.Clamp(tag.x, area.x + 4f * k, area.xMax - tagW - 4f * k);
            tag.y = Mathf.Clamp(tag.y, area.y + 40f * k, area.yMax - tagH - 34f * k);
            Fill(tag, new Color(Ink.r, Ink.g, Ink.b, .82f * alpha));
            Outline(tag, new Color(c.r, c.g, c.b, .9f * alpha), Mathf.Max(1f, k));
            Label(new Rect(tag.x + 8f * k, tag.y + 2f * k, tagW - 16f * k, tagH * .5f),
                (part + 1) + "  " + PartShort(part), small, new Color(1f, 1f, 1f, alpha));
            Pips(new Rect(tag.x + 8f * k, tag.y + tagH * .62f, tagW - 16f * k, 6f * k), level, new Color(c.r, c.g, c.b, alpha));
        }

        private void DrawPartPanel(Rect area, Event e)
        {
            Fill(area, new Color(.01f, .035f, .04f, .9f));
            Frame(area, Slate, .8f);
            float x = area.x + 16f * k, w = area.width - 32f * k;
            float y = area.y + 12f * k;
            if (selectedWeapon < 0)
            {
                Label(new Rect(x, area.y, w, area.height), GameLanguage.T("총기를 먼저 구하세요", "Find a gun first"), small, Slate * 1.8f);
                return;
            }

            // Part tabs.
            float tabH = 34f * k, gap = 6f * k;
            float tabW = (w - gap * (PrototypeWeapon.ModPartCount - 1)) / PrototypeWeapon.ModPartCount;
            for (int p = 0; p < PrototypeWeapon.ModPartCount; p++)
            {
                Rect tab = new Rect(x + p * (tabW + gap), y, tabW, tabH);
                bool selected = p == selectedPart;
                bool hovered = tab.Contains(e.mousePosition);
                Fill(tab, selected ? new Color(Amber.r, Amber.g, Amber.b, .9f) : hovered ? new Color(Cyan.r, Cyan.g, Cyan.b, .22f) : new Color(0f, 0f, 0f, .35f));
                Outline(tab, selected ? Amber : Cyan * .6f, Mathf.Max(1f, k));
                Label(tab, (p + 1) + " " + PartShort(p), smallCenter, selected ? Ink : Color.white);
                if (e.type == EventType.MouseDown && e.button == 0 && hovered) { SelectPart(p); e.Use(); }
            }
            y += tabH + 14f * k;

            int part = selectedPart;
            int level = weapon.ModLevel(selectedWeapon, Part(part));
            Label(new Rect(x, y, w, 28f * k), PartName(part), text, Amber);
            y += 30f * k;
            GUIStyle wrap = new GUIStyle(small) { wordWrap = true, alignment = TextAnchor.UpperLeft, clipping = TextClipping.Clip };
            Label(new Rect(x, y, w, 40f * k), PartDescription(part), wrap, new Color(.78f, .86f, .86f));
            y += 46f * k;

            Label(new Rect(x, y, w * .5f, 20f * k), GameLanguage.T("개조 단계", "TIER"), small, Green * .8f);
            Label(new Rect(x, y, w, 20f * k), level + " / " + PrototypeWeapon.MaxModLevel, monoRight, Color.white);
            y += 22f * k;
            Pips(new Rect(x, y, w, 10f * k), level, Green);
            y += 22f * k;

            // Tier list.
            for (int t = 1; t <= PrototypeWeapon.MaxModLevel; t++)
            {
                bool done = t <= level;
                bool next = t == level + 1;
                Color c = done ? Green : next ? Amber : Slate * 1.6f;
                string cost = GameLanguage.T("고철 ", "Scrap ") + ScrapCost[part, t - 1]
                    + (WoodCost[part, t - 1] > 0 ? GameLanguage.T(" · 나무 ", " · Wood ") + WoodCost[part, t - 1] : "");
                Label(new Rect(x, y, w, 20f * k), (done ? "■ " : "□ ") + t + GameLanguage.T("단계  ", "  ") + PartEffect(part, t), small, c);
                Label(new Rect(x, y, w, 20f * k), done ? GameLanguage.T("완료", "DONE") : cost, smallRight, c);
                y += 22f * k;
            }
            y += 8f * k;

            // Stats now -> after the next tier.
            int index = selectedWeapon;
            int nextLevel = Mathf.Min(level + 1, PrototypeWeapon.MaxModLevel);
            bool maxed = level >= PrototypeWeapon.MaxModLevel;
            int barrel = weapon.ModLevel(index, PrototypeWeapon.ModPart.Barrel);
            int magazine = weapon.ModLevel(index, PrototypeWeapon.ModPart.Magazine);
            int grip = weapon.ModLevel(index, PrototypeWeapon.ModPart.Grip);
            float damageNow = PrototypeWeapon.ModdedDamage(weapon.BaseSlotDamage(index), barrel);
            float damageNext = PrototypeWeapon.ModdedDamage(weapon.BaseSlotDamage(index), part == 0 ? nextLevel : barrel);
            int magNow = PrototypeWeapon.ModdedMagazine(weapon.BaseSlotMagazine(index), magazine);
            int magNext = PrototypeWeapon.ModdedMagazine(weapon.BaseSlotMagazine(index), part == 1 ? nextLevel : magazine);
            float reloadNow = PrototypeWeapon.ModdedReload(weapon.BaseSlotReloadSeconds(index), grip);
            float reloadNext = PrototypeWeapon.ModdedReload(weapon.BaseSlotReloadSeconds(index), part == 2 ? nextLevel : grip);
            Fill(new Rect(x, y, w, Mathf.Max(1f, k)), Cyan * .35f);
            y += 8f * k;
            StatRow(new Rect(x, y, w, 22f * k), GameLanguage.T("피해량", "DAMAGE"), Mathf.RoundToInt(damageNow).ToString(),
                Mathf.RoundToInt(damageNext).ToString(), !maxed && part == 0);
            y += 24f * k;
            StatRow(new Rect(x, y, w, 22f * k), GameLanguage.T("탄창", "MAGAZINE"), magNow.ToString(), magNext.ToString(), !maxed && part == 1);
            y += 24f * k;
            StatRow(new Rect(x, y, w, 22f * k), GameLanguage.T("재장전", "RELOAD"), reloadNow.ToString("0.00") + "s",
                reloadNext.ToString("0.00") + "s", !maxed && part == 2);
            y += 30f * k;

            // Upgrade button.
            float buttonH = 54f * k;
            Rect button = new Rect(x, Mathf.Min(y, area.yMax - buttonH - 12f * k), w, buttonH);
            if (maxed)
            {
                Fill(button, new Color(Green.r, Green.g, Green.b, .15f));
                Outline(button, Green, Mathf.Max(1f, 1.5f * k));
                Label(button, GameLanguage.T("최대 단계 개조 완료", "FULLY MODDED"), textCenter, Green);
                return;
            }
            int scrapNeed = ScrapCost[part, level], woodNeed = WoodCost[part, level];
            int scrapHave = inventory != null ? inventory.Count(PrototypeInventory.ItemType.Scrap) : 0;
            int woodHave = inventory != null ? inventory.Count(PrototypeInventory.ItemType.Wood) : 0;
            bool affordable = scrapHave >= scrapNeed && woodHave >= woodNeed;
            string label = GameLanguage.T(PartShort(part) + " " + (level + 1) + "단계 개조", "MOD " + PartShort(part) + " TIER " + (level + 1))
                + "\n" + GameLanguage.T("고철 ", "Scrap ") + scrapHave + "/" + scrapNeed
                + (woodNeed > 0 ? GameLanguage.T("   나무 ", "   Wood ") + woodHave + "/" + woodNeed : "");
            if (Button(button, label, affordable ? Amber : Danger, true, e))
                TryUpgrade(selectedWeapon, part);
        }

        private void StatRow(Rect r, string name, string now, string next, bool changes)
        {
            Label(new Rect(r.x, r.y, r.width * .45f, r.height), name, small, Green * .8f);
            Label(r, changes ? now + "  →  " + next : now, monoRight, changes ? Amber : Color.white);
        }
    }
}
