using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    // One place that owns the mouse cursor in ExplorationBlockout.
    // - Playing, driving, getting in/out of the Hound, building placement, opening drive:
    //   the cursor is hidden and locked to the centre of the screen.
    // - A window that needs the mouse (pause/options menu, inventory, L loadout, gun workbench,
    //   garage, build part menu, NPC dialogue): the Windows arrow stays hidden too; the cursor is
    //   only confined to the game window and a small game-style pointer is drawn instead.
    // It re-applies the state every frame (LateUpdate, runs last), so a window that forgets to
    // restore the cursor on close can no longer leave the arrow on screen.
    [DefaultExecutionOrder(10000)]
    public sealed class CursorControl : MonoBehaviour
    {
        public static CursorControl Instance { get; private set; }

        // Set to false to show nothing at all inside windows (no pointer).
        public static bool DrawGamePointer = true;

        public const string SceneName = "ExplorationBlockout";

        private static readonly Color PointerFill = new Color(.28f, .93f, 1f, 1f);   // CyberHud cyan
        private static readonly Color PointerEdge = new Color(.02f, .06f, .05f, .95f); // CyberHud ink

        private PrototypeInventory inventory;
        private BasicBuildingMode building;
        private float nextLookup;
        private Texture2D pointerTexture;
        private bool pointerMode;

        // True when an open window needs the mouse to be usable.
        public static bool PointerNeeded => Instance != null && Instance.ComputePointerNeeded();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == SceneName && Instance == null)
                new GameObject("Cursor Control").AddComponent<CursorControl>();
        }

        // Applies the right cursor state right now (other scripts call this when they open/close
        // something, so there is not even a single frame with the arrow visible).
        public static void Refresh()
        {
            if (Instance != null) Instance.Apply();
            else
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            if (pointerTexture != null) Destroy(pointerTexture);
        }

        private void LateUpdate() => Apply();

        private void OnApplicationFocus(bool focused)
        {
            if (focused) Apply();
        }

        private void Apply()
        {
            pointerMode = ComputePointerNeeded();
            CursorLockMode wanted = pointerMode ? CursorLockMode.Confined : CursorLockMode.Locked;
            if (Cursor.lockState != wanted) Cursor.lockState = wanted;
            if (Cursor.visible) Cursor.visible = false;
        }

        private bool ComputePointerNeeded()
        {
            GameMenu menu = GameMenu.Instance;
            if (menu != null && menu.CurrentScreen != GameMenu.ScreenState.Playing) return true;
            if (SettlementArrivalIntro.IsPlaying) return false;
            if (LoadoutWindow.IsOpen || GunWorkbenchWindow.IsOpen) return true;
            if (HoundGarageStation.AnyOpen || NpcDialogue.IsOpen) return true;

            if ((inventory == null || building == null) && Time.unscaledTime >= nextLookup)
            {
                nextLookup = Time.unscaledTime + .5f;
                if (inventory == null) inventory = FindFirstObjectByType<PrototypeInventory>();
                if (building == null) building = FindFirstObjectByType<BasicBuildingMode>();
            }
            if (inventory != null && inventory.isActiveAndEnabled && inventory.IsOpen) return true;
            if (building != null && building.SelectionOpen) return true;
            return false;
        }

        private void OnGUI()
        {
            GUI.depth = -10000; // drawn on top of every other IMGUI window
            if (!DrawGamePointer || !pointerMode || Event.current.type != EventType.Repaint) return;
            Mouse mouse = Mouse.current;
            if (mouse == null) return;
            if (pointerTexture == null) pointerTexture = BuildPointerTexture();

            Vector2 screen = mouse.position.ReadValue();
            float scale = Mathf.Max(1f, Screen.height / 1080f);
            float size = pointerTexture.width * scale;
            Matrix4x4 oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            GUI.DrawTexture(new Rect(screen.x - scale, Screen.height - screen.y - scale, size, size),
                pointerTexture);
            GUI.matrix = oldMatrix;
        }

        // Small arrow with a dark outline, hotspot at the top-left tip.
        private static Texture2D BuildPointerTexture()
        {
            const int size = 24;
            Vector2[] arrow =
            {
                new Vector2(1f, 1f), new Vector2(1f, 18f), new Vector2(5f, 14f),
                new Vector2(8f, 21f), new Vector2(11f, 19.6f), new Vector2(8f, 13f),
                new Vector2(13.5f, 13f)
            };
            bool[,] inside = new bool[size, size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    inside[x, y] = PointInPolygon(new Vector2(x + .5f, y + .5f), arrow);

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = "Game Pointer"
            };
            Color clear = new Color(0f, 0f, 0f, 0f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Color c = clear;
                    if (inside[x, y]) c = PointerFill;
                    else if (Near(inside, x, y, size)) c = PointerEdge;
                    texture.SetPixel(x, size - 1 - y, c); // texture rows go bottom-up
                }
            }
            texture.Apply(false, true);
            return texture;
        }

        private static bool Near(bool[,] inside, int x, int y, int size)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < size && ny < size && inside[nx, ny]) return true;
                }
            return false;
        }

        private static bool PointInPolygon(Vector2 p, Vector2[] poly)
        {
            bool result = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                if ((poly[i].y > p.y) != (poly[j].y > p.y)
                    && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    result = !result;
            }
            return result;
        }
    }
}
