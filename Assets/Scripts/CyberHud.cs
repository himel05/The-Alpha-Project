using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    // Cyberpunk + Fallout styled HUD built from the "Basic UI design" sprites
    // (Assets/Resources/UI/CyberHud). Draws the radar frame (top left), HP bar (bottom left),
    // ammo cells (bottom right) and the Tab weapon wheel. Created automatically on scene load.
    // If the sprites are missing the old IMGUI boxes stay in place.
    [DefaultExecutionOrder(-50)]
    public sealed class CyberHud : MonoBehaviour
    {
        public static CyberHud Instance { get; private set; }
        public static bool IsActive => Instance != null && Instance.isActiveAndEnabled && Instance.ready;
        public static bool WheelOpen => Instance != null && Instance.wheelOpen;
        // Pixels at the top left used by the radar frame, so older IMGUI boxes can sit below it.
        public static float TopLeftReserved => IsActive ? Instance.topLeftBottom + 6f : 0f;

        // ---- Layout, in the design file's pixel space (8000 x 4500) ----
        private const float RefW = 8000f, RefH = 4500f;
        private static readonly Rect MiniFrame = new Rect(96f, 93f, 1315f, 1414f);
        private static readonly Rect MiniInner = new Rect(192f, 188f, 1120f, 1124f);
        private static readonly Rect MiniTab = new Rect(1040f, 1400f, 340f, 96f);
        private static readonly Rect HpFrame = new Rect(96f, 3990f, 2339f, 416f);
        private const float HpFillU0 = (160f - 96f) / 2339f, HpFillU1 = (1814f - 96f) / 2339f;
        private static readonly Rect HpTab = new Rect(1880f, 4215f, 540f, 180f);
        private static readonly Rect AmmoFrame = new Rect(5830f, 4190f, 2084f, 216f);
        private const float CellLeft = 6000f, CellRight = 7871f, CellTop = 4226f, CellBottom = 4372f;
        private const float CellWidth = 80f, CellGap = 18f;
        private const float ArcHalfSize = 905f; // weapon_arc.png covers +-905 around the wheel centre
        private const float ArcInner = .525f, ArcOuter = .957f;
        private const int WheelSlots = 3;

        // ---- Palette: neon cyan frames, terminal green data, amber warnings ----
        private static readonly Color Cyan = new Color(.28f, .93f, 1f);
        private static readonly Color Green = new Color(.36f, 1f, .48f);
        private static readonly Color Amber = new Color(1f, .7f, .18f);
        private static readonly Color Danger = new Color(1f, .22f, .3f);
        private static readonly Color Magenta = new Color(1f, .16f, .78f);
        private static readonly Color Slate = new Color(.27f, .35f, .44f);
        private static readonly Color Ink = new Color(.02f, .06f, .05f);

        private Texture2D frameMini, frameHp, frameAmmo, hpFill, ammoCell, weaponArc;
        private Texture2D white, scanlines, ring, dot;
        private Font monoFont;
        private float styleScale = -1f;
        private float textK = 1f; // label box size relative to the 1080p default font
        private GUIStyle mono, monoRight, text, textCenter, monoCenter;

        private PrototypeWeapon weapon;
        private PrototypeInventory inventory;
        private FirstPersonController controller;
        private float nextLookup;
        private bool ready;
        private float topLeftBottom;

        private float shownHp = 1f, ghostHp = 1f, ghostHoldUntil;
        private int lastHealth = -1;
        private float damageFlash;
        private float glitchUntil, nextGlitch;
        private float flicker = 1f;
        private int lastAmmo = -1;
        private float ammoPulse;

        private readonly List<HostileNpc> hostiles = new List<HostileNpc>();
        private float nextHostileScan;

        private bool wheelOpen;
        private float wheelOpenedAt;
        private Vector2 wheelCursor;
        private int wheelHover = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Instance != null) return;
            GameObject host = new GameObject("Cyber HUD");
            DontDestroyOnLoad(host);
            host.AddComponent<CyberHud>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            const string folder = "UI/CyberHud/";
            frameMini = Resources.Load<Texture2D>(folder + "frame_minimap");
            frameHp = Resources.Load<Texture2D>(folder + "frame_hp");
            frameAmmo = Resources.Load<Texture2D>(folder + "frame_ammo");
            hpFill = Resources.Load<Texture2D>(folder + "hp_fill");
            ammoCell = Resources.Load<Texture2D>(folder + "ammo_cell");
            weaponArc = Resources.Load<Texture2D>(folder + "weapon_arc");
            if (frameMini == null || frameHp == null || frameAmmo == null || hpFill == null
                || ammoCell == null || weaponArc == null)
                Debug.LogWarning("CyberHud: sprites missing in Resources/UI/CyberHud, keeping the old HUD.");
            BuildGeneratedTextures();
            nextGlitch = Time.unscaledTime + Random.Range(5f, 10f);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (mapTexture != null) mapTexture.Release();
        }

        private bool SpritesLoaded => frameMini != null && frameHp != null && frameAmmo != null
            && hpFill != null && ammoCell != null && weaponArc != null;

        private void Update()
        {
            if (Time.unscaledTime >= nextLookup && (weapon == null || inventory == null))
            {
                nextLookup = Time.unscaledTime + 1f;
                if (weapon == null) weapon = FindAnyObjectByType<PrototypeWeapon>();
                if (inventory == null)
                    inventory = weapon != null ? weapon.GetComponent<PrototypeInventory>()
                        : FindAnyObjectByType<PrototypeInventory>();
                GameObject owner = weapon != null ? weapon.gameObject
                    : inventory != null ? inventory.gameObject : null;
                controller = owner != null ? owner.GetComponent<FirstPersonController>() : null;
            }
            ready = SpritesLoaded && (weapon != null || inventory != null);
            if (!ready) { wheelOpen = false; return; }

            float now = Time.unscaledTime;
            float dt = Time.unscaledDeltaTime;

            // Health: the bar follows damage quickly, an amber "ghost" trails behind it.
            if (inventory != null)
            {
                int health = inventory.Health;
                if (lastHealth >= 0 && health < lastHealth)
                {
                    damageFlash = 1f;
                    glitchUntil = now + .22f;
                    ghostHoldUntil = now + .45f;
                }
                lastHealth = health;
                float target = Mathf.Clamp01(health / 100f);
                shownHp = Mathf.MoveTowards(shownHp, target, dt * 2.5f);
                if (target > ghostHp) ghostHp = shownHp;
                else if (now >= ghostHoldUntil) ghostHp = Mathf.MoveTowards(ghostHp, shownHp, dt * .6f);
            }
            damageFlash = Mathf.MoveTowards(damageFlash, 0f, dt * 2.2f);

            if (weapon != null)
            {
                int ammo = weapon.Ammunition;
                if (lastAmmo >= 0 && ammo < lastAmmo) ammoPulse = 1f;
                lastAmmo = ammo;
            }
            ammoPulse = Mathf.MoveTowards(ammoPulse, 0f, dt * 6f);

            // CRT flicker plus the occasional glitch burst.
            flicker = .9f + .1f * Mathf.PerlinNoise(now * 9f, .37f);
            if (Random.value < .004f) flicker *= .7f;
            if (now >= nextGlitch)
            {
                glitchUntil = now + Random.Range(.06f, .14f);
                nextGlitch = now + Random.Range(5f, 11f);
            }

            if (now >= nextHostileScan)
            {
                nextHostileScan = now + .5f;
                hostiles.Clear();
                hostiles.AddRange(FindObjectsByType<HostileNpc>(FindObjectsSortMode.None));
            }

            UpdateWheel();
        }

        // Hold Tab: three arcs form a ring. Move the mouse toward a weapon and release Tab to equip it.
        private void UpdateWheel()
        {
            Keyboard keyboard = Keyboard.current;
            bool allowed = weapon != null && keyboard != null && !GameMenu.IsBlockingGameplay
                && !weapon.IsInVehicle && weapon.SlotCount > 0
                && (controller == null || !controller.BuildingMode)
                && (inventory == null || !inventory.IsOpen) && !LoadoutWindow.IsOpen;
            bool held = allowed && keyboard.tabKey.isPressed;

            if (held && !wheelOpen)
            {
                wheelOpen = true;
                wheelOpenedAt = Time.unscaledTime;
                wheelCursor = Vector2.zero;
                wheelHover = -1;
            }
            if (!wheelOpen) return;

            if (!held)
            {
                wheelOpen = false;
                // The three arcs are the three loadout slots (L window), not raw weapon indices.
                int chosen = allowed && wheelHover >= 0 ? weapon.EquippedLoadoutIndex(wheelHover) : -1;
                if (chosen >= 0) weapon.EquipSlotFromHud(chosen);
                wheelHover = -1;
                return;
            }

            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 delta = mouse.delta.ReadValue();
                wheelCursor += new Vector2(delta.x, -delta.y); // GUI space: y points down
                wheelCursor = Vector2.ClampMagnitude(wheelCursor, 160f);
            }
            if (wheelCursor.magnitude > 30f)
            {
                float best = -2f;
                for (int i = 0; i < WheelSlots; i++)
                {
                    float dotValue = Vector2.Dot(wheelCursor.normalized, SectorDirection(i));
                    if (dotValue > best) { best = dotValue; wheelHover = i; }
                }
            }
            if (keyboard.digit1Key.wasPressedThisFrame) wheelHover = 0;
            else if (keyboard.digit2Key.wasPressedThisFrame) wheelHover = 1;
            else if (keyboard.digit3Key.wasPressedThisFrame) wheelHover = 2;
            if (wheelHover >= WheelSlots) wheelHover = -1;
        }

        // Sector 0 points up, then clockwise. Same rotation GUIUtility.RotateAroundPivot applies.
        private static float SectorAngle(int index) => 180f + index * 120f;
        private static Vector2 SectorDirection(int index)
        {
            float radians = SectorAngle(index) * Mathf.Deg2Rad;
            return new Vector2(-Mathf.Sin(radians), Mathf.Cos(radians));
        }

        // ------------------------------------------------------------------ drawing

        // Options > UI size scales everything around its screen corner.
        private float Scale => Mathf.Min(Screen.width / RefW, Screen.height / RefH) * GameMenu.HudScale;
        private Rect TopLeft(Rect r) { float s = Scale; return new Rect(r.x * s, r.y * s, r.width * s, r.height * s); }
        private Rect BottomLeft(Rect r)
        {
            float s = Scale;
            return new Rect(r.x * s, Screen.height - (RefH - r.y) * s, r.width * s, r.height * s);
        }
        private Rect BottomRight(Rect r)
        {
            float s = Scale;
            return new Rect(Screen.width - (RefW - r.x) * s, Screen.height - (RefH - r.y) * s,
                r.width * s, r.height * s);
        }

        private void OnGUI()
        {
            if (!ready || Event.current.type == EventType.Layout) return;
            if (GameMenu.IsBlockingGameplay || SettlementArrivalIntro.IsPlaying || HoundGarageStation.AnyOpen || BasicBuildingMode.AnyActive) return;
            GUI.depth = 1;
            EnsureStyles();
            Color previous = GUI.color;
            bool glitching = Time.unscaledTime < glitchUntil;

            DrawMinimap(glitching);
            if (inventory != null) DrawHealth(glitching);
            if (weapon != null && !weapon.IsInVehicle) DrawAmmo(glitching);
            if (damageFlash > 0f) DrawDamageFlash();
            if (wheelOpen) DrawWheel();
            GUI.color = previous;
        }

        // Neon frame: soft bloom copies, chromatic split while glitching, then the crisp frame.
        private void DrawNeon(Rect rect, Texture2D texture, Color color, bool glitching, float intensity = 1f)
        {
            float a = flicker * intensity;
            for (int i = 3; i >= 1; i--)
            {
                float grow = i * 2.2f;
                GUI.color = new Color(color.r, color.g, color.b, .11f * a);
                GUI.DrawTexture(new Rect(rect.x - grow, rect.y - grow, rect.width + grow * 2f,
                    rect.height + grow * 2f), texture);
            }
            if (glitching)
            {
                float shift = Random.Range(2f, 6f);
                GUI.color = new Color(Magenta.r, Magenta.g, Magenta.b, .55f);
                GUI.DrawTexture(new Rect(rect.x - shift, rect.y, rect.width, rect.height), texture);
                GUI.color = new Color(Cyan.r * .6f, 1f, 1f, .55f);
                GUI.DrawTexture(new Rect(rect.x + shift, rect.y, rect.width, rect.height), texture);
            }
            GUI.color = new Color(color.r, color.g, color.b, a);
            GUI.DrawTexture(rect, texture);
        }

        private void DrawScanlines(Rect rect, float alpha)
        {
            GUI.color = new Color(0f, 0f, 0f, alpha);
            float scroll = Time.unscaledTime * .5f;
            GUI.DrawTextureWithTexCoords(rect, scanlines,
                new Rect(0f, scroll, rect.width / 4f, rect.height / 3f));
        }

        private void Fill(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, white);
        }

        private void GlowLabel(Rect rect, string content, GUIStyle style, Color color)
        {
            GUI.color = new Color(color.r, color.g, color.b, .35f * flicker);
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), content, style);
            GUI.Label(new Rect(rect.x - 1f, rect.y - 1f, rect.width, rect.height), content, style);
            GUI.color = new Color(color.r, color.g, color.b, flicker);
            GUI.Label(rect, content, style);
        }

        // Top left: live minimap. A top-down camera follows the player (screen up = facing direction)
        // and renders into a texture drawn inside the design's square frame, with enemy dots on top.
        private const float MapRange = 90f;     // metres from the centre to the frame edge (wide view)
        private const float MapHeight = 150f;   // camera height above the player
        private Camera mapCamera;
        private RenderTexture mapTexture;

        private static HoundV2DriverSeat cachedSeat;

        // The car the player is driving, or null on foot. Shared with QuestTrackerHud distances.
        public static Transform DrivingVehicle(FirstPersonController player)
        {
            if (player == null || (!player.IsInVehicle && player.gameObject.activeInHierarchy)) return null;
            if (cachedSeat == null) cachedSeat = FindAnyObjectByType<HoundV2DriverSeat>();
            if (cachedSeat != null) return cachedSeat.transform;
            return Camera.main != null ? Camera.main.transform : null;
        }

        // Where distances and the minimap are measured from: the player, or their car while driving.
        public static Vector3 PlayerPosition(FirstPersonController player)
        {
            Transform car = DrivingVehicle(player);
            return car != null ? car.position : player != null ? player.transform.position : Vector3.zero;
        }

        private bool TryGetMapFocus(out Vector3 position, out float yaw)
        {
            position = Vector3.zero;
            yaw = 0f;
            Transform player = weapon != null ? weapon.transform : inventory != null ? inventory.transform : null;
            if (player == null) return false;
            // While driving, the player object is switched off where they got in, so follow the car.
            Transform car = DrivingVehicle(controller);
            Transform focus = car != null ? car : player;
            position = focus.position;
            yaw = focus.eulerAngles.y;
            return true;
        }

        private void LateUpdate()
        {
            bool show = ready && !GameMenu.IsBlockingGameplay && TryGetMapFocus(out _, out _);
            if (!show)
            {
                if (mapCamera != null) mapCamera.enabled = false;
                return;
            }
            if (mapCamera == null) CreateMapCamera();
            TryGetMapFocus(out Vector3 position, out float yaw);
            mapCamera.enabled = true;
            mapCamera.transform.SetPositionAndRotation(position + Vector3.up * MapHeight,
                Quaternion.Euler(90f, yaw, 0f));
        }

        private void CreateMapCamera()
        {
            mapTexture = new RenderTexture(512, 512, 16, RenderTextureFormat.ARGB32) { name = "Minimap" };
            GameObject holder = new GameObject("Minimap Camera");
            holder.transform.SetParent(transform, false);
            mapCamera = holder.AddComponent<Camera>();
            mapCamera.orthographic = true;
            mapCamera.orthographicSize = MapRange;
            mapCamera.nearClipPlane = 1f;
            mapCamera.farClipPlane = MapHeight + 200f;
            mapCamera.clearFlags = CameraClearFlags.SolidColor;
            mapCamera.backgroundColor = new Color(.02f, .06f, .05f, 1f);
            mapCamera.cullingMask = ~(1 << 2); // skip Ignore Raycast (held gun models)
            mapCamera.depth = -50f;
            mapCamera.allowHDR = false;
            mapCamera.allowMSAA = false;
            mapCamera.targetTexture = mapTexture;
            var urp = mapCamera.GetUniversalAdditionalCameraData();
            if (urp != null)
            {
                urp.renderShadows = false;
                urp.renderPostProcessing = false;
            }
        }

        private void DrawMinimap(bool glitching)
        {
            Rect frame = TopLeft(MiniFrame);
            Rect inner = TopLeft(MiniInner);
            topLeftBottom = frame.yMax;
            Fill(inner, new Color(.01f, .07f, .05f, .9f));
            Vector2 centre = inner.center;
            float radius = Mathf.Min(inner.width, inner.height) * .5f;

            bool hasFocus = TryGetMapFocus(out Vector3 focus, out float yaw);
            if (mapTexture != null && mapCamera != null && mapCamera.enabled)
            {
                // Square map; the texture is square and the inner frame nearly so.
                GUI.color = new Color(1f, 1f, 1f, flicker);
                GUI.DrawTexture(new Rect(centre.x - radius, centre.y - radius, radius * 2f, radius * 2f), mapTexture);
            }

            Vector3 goal = Vector3.zero;
            string goalLabel = null;
            bool navigating = hasFocus && QuestTrackerHud.TryGetCurrentObjective(out goal, out goalLabel);
            if (navigating) DrawNavigationRoute(centre, radius, focus, yaw, goal);

            if (hasFocus)
            {
                Quaternion toLocal = Quaternion.Euler(0f, -yaw, 0f);
                foreach (HostileNpc hostile in hostiles)
                {
                    if (hostile == null || hostile.IsDead || !hostile.isActiveAndEnabled) continue;
                    Vector3 offset = toLocal * (hostile.transform.position - focus);
                    Vector2 flat = new Vector2(offset.x, -offset.z) / MapRange;
                    if (Mathf.Abs(flat.x) > .97f || Mathf.Abs(flat.y) > .97f) continue;
                    Vector2 p = centre + flat * radius;
                    float pulse = .65f + .35f * Mathf.Sin(Time.unscaledTime * 6f);
                    float size = Mathf.Max(6f, radius * .06f);
                    GUI.color = new Color(Danger.r, Danger.g, Danger.b, .35f * pulse);
                    GUI.DrawTexture(new Rect(p.x - size, p.y - size, size * 2f, size * 2f), dot);
                    GUI.color = new Color(Danger.r, Danger.g, Danger.b, pulse);
                    GUI.DrawTexture(new Rect(p.x - size * .45f, p.y - size * .45f, size * .9f, size * .9f), dot);
                }
                // North marker moves around the edge as the player turns.
                Vector2 north = new Vector2(-Mathf.Sin(yaw * Mathf.Deg2Rad), -Mathf.Cos(yaw * Mathf.Deg2Rad));
                float edge = radius - 12f;
                float k = edge / Mathf.Max(Mathf.Abs(north.x), Mathf.Abs(north.y));
                Vector2 n = centre + north * k;
                GlowLabel(new Rect(n.x - 12f * textK, n.y - 11f * textK, 24f * textK, 22f * textK), "N", monoCenter, Amber);
            }
            GlowLabel(new Rect(centre.x - 11f * textK, centre.y - 12f * textK, 22f * textK, 24f * textK), "\u25B2", textCenter, Cyan);

            DrawScanlines(inner, .08f);
            DrawNeon(frame, frameMini, Cyan, glitching);

            // Heading readout in the frame's bottom tab.
            int heading = Mathf.RoundToInt(Mathf.Repeat(yaw, 360f)) % 360;
            string[] points = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            string label = heading.ToString("000") + "\u00B0 " + points[Mathf.RoundToInt(heading / 45f) % 8];
            GUI.color = Ink;
            GUI.Label(TopLeft(MiniTab), label, monoCenter);

            if (navigating) DrawNavigationReadout(frame, focus, yaw, goal, goalLabel);
        }

        // ---- Minimap navigation: guides the player to the current quest objective ----

        private static Vector2 MapPoint(Vector3 world, Vector3 focus, float yaw)
        {
            Vector3 offset = Quaternion.Euler(0f, -yaw, 0f) * (world - focus);
            return new Vector2(offset.x, -offset.z) / MapRange; // -1..1 = frame edge, GUI y down
        }

        private readonly RoadNavigator roadNav = new RoadNavigator();

        // Animated dashed route along the roads (RoadNavigator); where it leaves the frame an arrow points onward.
        private void DrawNavigationRoute(Vector2 centre, float radius, Vector3 focus, float yaw, Vector3 goal)
        {
            roadNav.Update(focus, goal);
            List<Vector3> route = roadNav.Route;
            if (route.Count < 2) return;
            const float limit = .93f; // stay inside the frame's inner border
            float width = Mathf.Max(2.5f, radius * .028f);
            float dash = Mathf.Max(6f, radius * .07f), gap = dash * .7f;
            float phase = Time.unscaledTime * dash * 2.4f % (dash + gap);
            float walked = 0f;
            bool exited = false;
            Matrix4x4 saved = GUI.matrix;
            for (int i = 1; i < route.Count && !exited; i++)
            {
                Vector2 a = MapPoint(route[i - 1], focus, yaw), b = MapPoint(route[i], focus, yaw);
                if (!ClipToSquare(ref a, ref b, limit, out bool leaves))
                {
                    if (Mathf.Max(Mathf.Abs(a.x), Mathf.Abs(a.y)) > limit) break; // already outside
                    continue;
                }
                Vector2 pa = centre + a * radius, pb = centre + b * radius;
                Vector2 delta = pb - pa;
                float length = delta.magnitude;
                if (length > .5f)
                {
                    float angle = Mathf.Atan2(delta.x, -delta.y) * Mathf.Rad2Deg;
                    GUI.matrix = saved;
                    GUIUtility.RotateAroundPivot(angle, pa);
                    // Dashes continue seamlessly from one segment to the next.
                    float offset = (walked - phase) % (dash + gap);
                    if (offset < 0f) offset += dash + gap;
                    for (float d = -offset; d < length; d += dash + gap)
                    {
                        float from = Mathf.Max(d, 0f), to = Mathf.Min(d + dash, length);
                        if (to <= from) continue;
                        Fill(new Rect(pa.x - width * 1.8f, pa.y - to, width * 3.6f, to - from), new Color(0f, 0f, 0f, .4f));
                        Fill(new Rect(pa.x - width * .5f, pa.y - to, width, to - from),
                            new Color(Amber.r, Amber.g, Amber.b, .95f * flicker));
                    }
                    // Round joint so corners read as one line.
                    GUI.matrix = saved;
                    GUI.color = new Color(Amber.r, Amber.g, Amber.b, .9f * flicker);
                    GUI.DrawTexture(new Rect(pb.x - width * .6f, pb.y - width * .6f, width * 1.2f, width * 1.2f), dot);
                    walked += length;
                }
                if (leaves)
                {
                    exited = true;
                    float angle = Mathf.Atan2(delta.x, -delta.y) * Mathf.Rad2Deg;
                    GUIUtility.RotateAroundPivot(angle, pb);
                    GlowLabel(new Rect(pb.x - 14f * textK, pb.y - 16f * textK, 28f * textK, 28f * textK),
                        "\u25B2", textCenter, Amber);
                }
            }
            GUI.matrix = saved;

            Vector2 goalPoint = MapPoint(goal, focus, yaw);
            if (Mathf.Max(Mathf.Abs(goalPoint.x), Mathf.Abs(goalPoint.y)) <= limit)
            {
                // Destination: pulsing ring plus a diamond.
                Vector2 end = centre + goalPoint * radius;
                float pulse = .6f + .4f * Mathf.Sin(Time.unscaledTime * 5f);
                float ringSize = radius * (.1f + .05f * pulse);
                GUI.color = new Color(Amber.r, Amber.g, Amber.b, .8f * pulse);
                GUI.DrawTexture(new Rect(end.x - ringSize, end.y - ringSize, ringSize * 2f, ringSize * 2f), ring);
                float size = Mathf.Max(8f, radius * .07f);
                GUIUtility.RotateAroundPivot(45f, end);
                Fill(new Rect(end.x - size * .5f - 2f, end.y - size * .5f - 2f, size + 4f, size + 4f), new Color(0f, 0f, 0f, .6f));
                Fill(new Rect(end.x - size * .5f, end.y - size * .5f, size, size), new Color(Amber.r, Amber.g, Amber.b, .95f));
                GUI.matrix = saved;
            }
        }

        // Liang-Barsky clip of segment a-b to the square [-limit, limit]. `leaves` = b was cut off.
        private static bool ClipToSquare(ref Vector2 a, ref Vector2 b, float limit, out bool leaves)
        {
            leaves = false;
            Vector2 d = b - a;
            float t0 = 0f, t1 = 1f;
            float[] p = { -d.x, d.x, -d.y, d.y };
            float[] q = { a.x + limit, limit - a.x, a.y + limit, limit - a.y };
            for (int i = 0; i < 4; i++)
            {
                if (Mathf.Approximately(p[i], 0f)) { if (q[i] < 0f) return false; continue; }
                float r = q[i] / p[i];
                if (p[i] < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
                else { if (r < t0) return false; if (r < t1) t1 = r; }
            }
            Vector2 start = a;
            a = start + d * t0;
            b = start + d * t1;
            leaves = t1 < 1f;
            return true;
        }

        // Under the frame: turn hint, distance along the route and the objective name.
        private void DrawNavigationReadout(Rect frame, Vector3 focus, float yaw, Vector3 goal, string goalLabel)
        {
            Vector3 toGoal = goal - focus;
            toGoal.y = 0f;
            float distance = roadNav.Route.Count >= 2 ? roadNav.Length : toGoal.magnitude;
            string distanceText = distance >= 1000f ? (distance / 1000f).ToString("0.0") + "km" : distance.ToString("0") + "m";
            string hint;
            if (toGoal.magnitude < 6f) hint = GameLanguage.T("● 도착", "● ARRIVED");
            else
            {
                // Steer toward a point a little way down the route, so turns show before the corner.
                Vector3 ahead = roadNav.Route.Count >= 2 ? roadNav.PointAhead(25f) - focus : toGoal;
                float turn = Mathf.DeltaAngle(yaw, Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg);
                hint = Mathf.Abs(turn) <= 25f ? GameLanguage.T("↑ 직진", "↑ AHEAD")
                    : Mathf.Abs(turn) >= 135f ? GameLanguage.T("↓ 유턴", "↓ TURN BACK")
                    : turn > 0f ? GameLanguage.T("→ 우회전", "→ TURN RIGHT") : GameLanguage.T("← 좌회전", "← TURN LEFT");
            }
            string mode = roadNav.FollowsRoad ? GameLanguage.T("  [도로]", "  [ROAD]") : "";
            float lineH = 26f * textK;
            Rect first = new Rect(frame.x + 6f, frame.yMax + 4f, frame.width * 1.6f, lineH);
            Fill(new Rect(frame.x + 2f, frame.yMax + 2f, frame.width - 4f, lineH * 2f + 6f), new Color(Ink.r, Ink.g, Ink.b, .55f));
            GlowLabel(first, hint + "   " + distanceText + mode, text, Amber);
            GlowLabel(new Rect(first.x, first.y + lineH, first.width, lineH), goalLabel ?? "", text, Green);
            topLeftBottom = frame.yMax + lineH * 2f + 8f;
        }

        // Bottom left: HP fill shrinks with damage inside the design's frame.
        private void DrawHealth(bool glitching)
        {
            Rect frame = BottomLeft(HpFrame);
            int health = inventory.Health;
            Color barColor = shownHp > .5f ? Green : shownHp > .25f ? Amber : Danger;
            bool critical = shownHp <= .25f;
            float pulse = critical ? .6f + .4f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 5f)) : 1f;

            // Empty track, then the trailing damage ghost, then the live value.
            DrawFillPortion(frame, 1f, new Color(barColor.r, barColor.g, barColor.b, .1f));
            if (ghostHp > shownHp + .002f)
                DrawFillPortion(frame, ghostHp, new Color(Amber.r, Amber.g, Amber.b, .75f));
            for (int i = 2; i >= 1; i--)
            {
                float grow = i * 2.5f;
                Rect bloom = new Rect(frame.x - grow, frame.y - grow, frame.width + grow * 2f, frame.height + grow * 2f);
                DrawFillPortion(bloom, shownHp, new Color(barColor.r, barColor.g, barColor.b, .14f * pulse));
            }
            DrawFillPortion(frame, shownHp, new Color(barColor.r, barColor.g, barColor.b, .92f * flicker * pulse));

            // Segment ticks across the bar (Fallout style), plus scanlines.
            float x0 = frame.x + frame.width * HpFillU0, x1 = frame.x + frame.width * HpFillU1;
            float top = frame.y + frame.height * (58f / 416f), bottom = frame.y + frame.height * (358f / 416f);
            for (int i = 1; i < 10; i++)
            {
                float x = Mathf.Lerp(x0, x1, i / 10f);
                Fill(new Rect(x, top, Mathf.Max(1f, Scale * 10f), bottom - top), new Color(0f, 0f, 0f, .28f));
            }
            DrawScanlines(new Rect(x0, top, x1 - x0, bottom - top), .3f);

            DrawNeon(frame, frameHp, critical ? Danger : Cyan, glitching, critical ? pulse : 1f);

            GUI.color = Ink;
            GUI.Label(BottomLeft(HpTab), "HP " + health, monoCenter);
            Rect caption = new Rect(frame.x + 6f, frame.y - 34f * textK, 320f * textK, 32f * textK);
            GlowLabel(caption, GameLanguage.T("생체 신호", "VITALS") + (critical ? "  !! " + GameLanguage.T("위험", "CRITICAL") : ""),
                text, critical ? Danger : Green);
        }

        private void DrawFillPortion(Rect frame, float fraction, Color color)
        {
            float u = Mathf.Lerp(HpFillU0, HpFillU1, Mathf.Clamp01(fraction));
            if (u <= 0f) return;
            GUI.color = color;
            GUI.DrawTextureWithTexCoords(new Rect(frame.x, frame.y, frame.width * u, frame.height),
                hpFill, new Rect(0f, 0f, u, 1f));
        }

        // Bottom right: one cell per round in the magazine; spent rounds go dark from the left.
        private void DrawAmmo(bool glitching)
        {
            Rect frame = BottomRight(AmmoFrame);
            Rect caption = new Rect(frame.x, frame.y - 34f * textK, frame.width - 6f, 32f * textK);
            if (!weapon.HasEquippedWeapon)
            {
                DrawNeon(frame, frameAmmo, Slate, glitching, .8f);
                GlowLabel(caption, GameLanguage.T("비무장", "UNARMED"), monoRight, Amber);
                return;
            }

            int magazine = Mathf.Max(1, weapon.MagazineSize);
            int ammo = Mathf.Clamp(weapon.Ammunition, 0, magazine);
            bool reloading = weapon.IsReloading;
            bool low = ammo <= Mathf.Max(1, magazine / 4);
            Color live = low ? Amber : Green;
            if (ammo == 0) live = Danger;

            float pitch = Mathf.Min(CellWidth + CellGap, (CellRight - CellLeft + CellGap) / magazine);
            float width = pitch - Mathf.Min(CellGap, pitch * .25f);
            float padX = width * 8f / 80f, padY = (CellBottom - CellTop) * 8f / 146f;
            int reloadLit = reloading ? Mathf.RoundToInt(weapon.ReloadProgress * magazine) : 0;
            for (int i = 0; i < magazine; i++)
            {
                float right = CellRight - i * pitch;
                Rect cell = BottomRight(new Rect(right - width - padX, CellTop - padY, width + padX * 2f,
                    CellBottom - CellTop + padY * 2f));
                bool lit = i < ammo;
                Color color;
                if (lit) color = new Color(live.r, live.g, live.b, .95f * flicker);
                else if (reloading && i < reloadLit)
                    color = new Color(Amber.r, Amber.g, Amber.b, .45f + .3f * Mathf.Sin(Time.unscaledTime * 18f));
                else color = new Color(live.r, live.g, live.b, .1f);
                if (lit && i == ammo - 1 && ammoPulse > 0f)
                {
                    GUI.color = new Color(1f, 1f, 1f, ammoPulse * .8f);
                    GUI.DrawTexture(new Rect(cell.x - 3f, cell.y - 3f, cell.width + 6f, cell.height + 6f), ammoCell);
                }
                if (lit)
                {
                    GUI.color = new Color(live.r, live.g, live.b, .18f);
                    GUI.DrawTexture(new Rect(cell.x - 2f, cell.y - 2f, cell.width + 4f, cell.height + 4f), ammoCell);
                }
                GUI.color = color;
                GUI.DrawTexture(cell, ammoCell);
            }
            DrawScanlines(BottomRight(new Rect(CellLeft, CellTop, CellRight - CellLeft, CellBottom - CellTop)), .25f);
            DrawNeon(frame, frameAmmo, ammo == 0 ? Danger : Cyan, glitching);

            int reserve = weapon.ReserveRounds(weapon.ActiveSlot);
            string count = ammo.ToString("00") + " / " + magazine.ToString("00")
                + (reserve >= 0 ? "  [" + reserve + "]" : "");
            GlowLabel(caption, count, monoRight, live);
            string status = reloading ? GameLanguage.T("재장전 중...", "RELOADING...")
                : ammo == 0 ? GameLanguage.T("탄약 없음 - R", "EMPTY - R") : weapon.SlotName(weapon.ActiveSlot);
            GlowLabel(new Rect(frame.x + frame.width * .08f, frame.y - 34f * textK, frame.width * .6f, 32f * textK), status, text,
                reloading || ammo == 0 ? Amber : Cyan);
        }

        private void DrawDamageFlash()
        {
            float a = damageFlash * .35f;
            float edge = Mathf.Min(Screen.width, Screen.height) * .08f;
            Color c = new Color(Danger.r, Danger.g, Danger.b, a);
            Fill(new Rect(0f, 0f, Screen.width, edge), c);
            Fill(new Rect(0f, Screen.height - edge, Screen.width, edge), c);
            Fill(new Rect(0f, edge, edge, Screen.height - edge * 2f), c);
            Fill(new Rect(Screen.width - edge, edge, edge, Screen.height - edge * 2f), c);
        }

        private void DrawWheel()
        {
            float open = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Time.unscaledTime - wheelOpenedAt) / .12f));
            Fill(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, .02f, .02f, .5f * open));
            DrawScanlines(new Rect(0f, 0f, Screen.width, Screen.height), .18f * open);

            Vector2 centre = new Vector2(Screen.width * .5f, Screen.height * .5f);
            float half = ArcHalfSize * Scale * 1.15f * Mathf.Lerp(.85f, 1f, open);
            Matrix4x4 saved = GUI.matrix;
            for (int i = 0; i < WheelSlots; i++)
            {
                int slot = weapon.EquippedLoadoutIndex(i);
                bool exists = slot >= 0;
                bool owned = exists && weapon.IsSlotOwned(slot);
                bool hovered = i == wheelHover;
                bool active = exists && slot == weapon.ActiveSlot && weapon.HasEquippedWeapon;
                Vector2 push = hovered ? SectorDirection(i) * half * .05f : Vector2.zero;
                Rect rect = new Rect(centre.x - half + push.x, centre.y - half + push.y, half * 2f, half * 2f);

                GUI.matrix = saved;
                GUIUtility.RotateAroundPivot(SectorAngle(i), centre + push);
                Color baseColor = !owned ? new Color(.16f, .18f, .2f) : hovered ? Cyan : active ? Green * .75f : Slate;
                DrawNeon(rect, weaponArc, new Color(baseColor.r, baseColor.g, baseColor.b),
                    hovered && Time.unscaledTime < glitchUntil, (hovered ? 1f : .85f) * open);
                GUI.matrix = saved;

                Vector2 labelPos = centre + push + SectorDirection(i) * half * (ArcInner + ArcOuter) * .5f;
                Rect labelRect = new Rect(labelPos.x - 110f * textK, labelPos.y - 24f * textK, 220f * textK, 48f * textK);
                string name = exists ? weapon.SlotName(slot) : GameLanguage.T("비어 있음", "EMPTY");
                string detail = !exists ? GameLanguage.T("L: 로드아웃", "L: LOADOUT") : !owned ? GameLanguage.T("잠김", "LOCKED")
                    : weapon.SlotRounds(slot) + " / " + weapon.SlotMagazine(slot);
                Color labelColor = !owned ? new Color(.55f, .6f, .6f) : hovered ? Ink : Green;
                GUI.color = labelColor;
                GUI.Label(new Rect(labelRect.x, labelRect.y, labelRect.width, 24f * textK), (i + 1) + "  " + name, textCenter);
                GUI.Label(new Rect(labelRect.x, labelRect.y + 22f * textK, labelRect.width, 24f * textK), detail, monoCenter);
            }

            Rect hub = new Rect(centre.x - 150f * textK, centre.y - 26f * textK, 300f * textK, 52f * textK);
            int hoverSlot = wheelHover >= 0 ? weapon.EquippedLoadoutIndex(wheelHover) : -1;
            string title = wheelHover < 0 ? GameLanguage.T("무기 선택", "SELECT WEAPON")
                : hoverSlot >= 0 ? weapon.SlotName(hoverSlot) : GameLanguage.T("빈 슬롯", "EMPTY SLOT");
            GlowLabel(new Rect(hub.x, hub.y, hub.width, 26f * textK), title, textCenter, Cyan);
            GlowLabel(new Rect(hub.x, hub.y + 26f * textK, hub.width, 24f * textK),
                GameLanguage.T("마우스로 고르고 Tab을 떼기", "Aim mouse, release Tab"), textCenter, Green * .8f);
        }

        // ------------------------------------------------------------------ assets

        private void EnsureStyles()
        {
            if (mono != null && Mathf.Approximately(styleScale, GameMenu.HudScale)) return;
            styleScale = GameMenu.HudScale;
            if (monoFont == null) monoFont = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Lucida Console", "Courier New" }, 16);
            int size = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 50f * styleScale), 10, 40);
            textK = size / 22f;
            mono = new GUIStyle(GUI.skin.label) { font = monoFont, fontSize = size, fontStyle = FontStyle.Bold };
            mono.normal.textColor = Color.white;
            // Never clip glyphs (Hangul in particular is taller than the label boxes).
            mono.clipping = TextClipping.Overflow;
            mono.wordWrap = false;
            mono.padding = new RectOffset(0, 0, 0, 0);
            mono.alignment = TextAnchor.LowerLeft;
            monoRight = new GUIStyle(mono) { alignment = TextAnchor.LowerRight };
            monoCenter = new GUIStyle(mono) { alignment = TextAnchor.MiddleCenter };
            // Korean text uses the default skin font, which has Hangul fallback.
            text = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = FontStyle.Bold };
            text.normal.textColor = Color.white;
            text.clipping = TextClipping.Overflow;
            text.wordWrap = false;
            text.padding = new RectOffset(0, 0, 0, 0);
            text.alignment = TextAnchor.LowerLeft;
            textCenter = new GUIStyle(text) { alignment = TextAnchor.MiddleCenter };
        }

        private void BuildGeneratedTextures()
        {
            white = Texture2D.whiteTexture;

            scanlines = new Texture2D(1, 3, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            scanlines.SetPixels(new[] { Color.clear, Color.clear, Color.white });
            scanlines.Apply();

            const int size = 128;
            ring = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            dot = new Texture2D(32, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x - size * .5f + .5f, y - size * .5f + .5f).magnitude;
                float a = Mathf.Clamp01(1.5f - Mathf.Abs(d - (size * .5f - 2f)));
                ring.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
            for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                float d = new Vector2(x - 15.5f, y - 15.5f).magnitude / 16f;
                dot.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(1f - d * d)));
            }
            ring.Apply();
            dot.Apply();
        }
    }
}
