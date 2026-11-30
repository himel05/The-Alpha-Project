using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace AlphaProject
{
    [DefaultExecutionOrder(-10000)]
    public sealed class GameMenu : MonoBehaviour
    {
        public enum ScreenState { Playing, Main, Pause, Options, ConfirmNew, ConfirmLoad, Loading }
        public static GameMenu Instance { get; private set; }
        private static GameSaveData pendingLoad;
        private static bool pendingNew;
        private static int blockThroughFrame = -1;
        // The L loadout window also blocks gameplay input while it is open.
        public static bool IsBlockingGameplay => (Instance != null
            && (Instance.screen != ScreenState.Playing || Time.frameCount <= blockThroughFrame))
            || LoadoutWindow.IsOpen || GunWorkbenchWindow.IsOpen;
        public static float LookSensitivity { get; private set; } = 1f;
        // HUD size multiplier used by CyberHud (Options > UI size). Saved in PlayerPrefs.
        public static float HudScale { get; private set; } = 1f;
        public ScreenState CurrentScreen => screen;
        public bool HasSession => hasSession;

        private ScreenState screen = ScreenState.Loading;
        private ScreenState returnScreen;
        private FirstPersonController player;
        private PrototypeInventory inventory;
        private PrototypeWeapon weapon;
        private BasicBuildingMode building;
        private HoundV3Customization hound;
        private HoundV2DriverSeat seat;
        private WorldSaveRegistry world;
        private readonly HoundMenuPreview preview = new();
        private GameSaveData saved;
        private bool hasSession;
        private string status = "";
        private float volume = 1f;
        private float previousScale = 1f;
        private Font menuFont;
        private GUIStyle labelStyle, titleStyle, buttonStyle, smallStyle;
        private readonly Color ink = new(.055f, .068f, .079f, 1f);
        private readonly Color accent = new(.90f, .65f, .28f, 1f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            pendingLoad = null;
            pendingNew = false;
            blockThroughFrame = -1;
#if UNITY_EDITOR
            GameSaveStore.EditorSavePathOverride = null;
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            SceneManager.sceneLoaded -= SceneLoaded;
            SceneManager.sceneLoaded += SceneLoaded;
        }

        private static void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "ExplorationBlockout" && Instance == null)
                new GameObject("Game Menu & Save System").AddComponent<GameMenu>();
        }

        private void Awake()
        {
            Instance = this;
            volume = PlayerPrefs.GetFloat("Settings.MasterVolume", 1f);
            LookSensitivity = PlayerPrefs.GetFloat("Settings.LookSensitivity", 1f);
            HudScale = Mathf.Clamp(PlayerPrefs.GetFloat("Settings.HudScale", 1f), .6f, 1.6f);
            AudioListener.volume = volume;
        }

        private IEnumerator Start()
        {
            // Let scene bootstrap and enemy Start methods finish before capturing stable object IDs.
            yield return null;
            player = FindAnyObjectByType<FirstPersonController>();
            inventory = player.GetComponent<PrototypeInventory>();
            weapon = player.GetComponent<PrototypeWeapon>();
            building = player.GetComponent<BasicBuildingMode>();
            hound = FindAnyObjectByType<HoundV3Customization>();
            seat = hound.GetComponent<HoundV2DriverSeat>();
            world = new WorldSaveRegistry(building, inventory);
            if (!GameSaveStore.TryRead(out saved, out string readError)
                && System.IO.File.Exists(GameSaveStore.SavePath)) status = readError;
            if (pendingLoad != null)
            {
                GameSaveData data = pendingLoad;
                pendingLoad = null;
                try { Restore(data); }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    status = "Could not restore the game. Your save file has not been changed.";
                    ShowMain();
                    yield break;
                }
                BeginPlaying();
            }
            else if (pendingNew)
            {
                pendingNew = false;
                BeginPlaying();
                // Opening drive into the main settlement (saves again when it ends).
                SettlementArrivalIntro.Begin(player, hound.GetComponent<HoundV2Controller>(), seat);
                SaveGame();
            }
            else ShowMain();
        }

        private void Update()
        {
            if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) return;
            switch (screen)
            {
                case ScreenState.Playing:
                    if (LoadoutWindow.CloseIfOpen()) break; // Esc closes the loadout window first
                    if (GunWorkbenchWindow.CloseIfOpen()) break; // ...and the gun workbench
                    PauseGame();
                    break;
                case ScreenState.Pause: ResumeGame(); break;
                case ScreenState.Options: CloseOptions(); break;
                case ScreenState.ConfirmNew:
                case ScreenState.ConfirmLoad: screen = returnScreen; break;
            }
        }

        // Cursor state for menus is handled by CursorControl (game pointer instead of the OS arrow).

        private void CloseInteractions()
        {
            LoadoutWindow.CloseIfOpen();
            GunWorkbenchWindow.CloseIfOpen();
            inventory.CloseMenu();
            building.CloseForMenu();
            foreach (var garage in FindObjectsByType<HoundGarageStation>())
                if (garage.IsOpen) garage.ExitGarage();
        }

        public void PauseGame()
        {
            if (screen != ScreenState.Playing) return;
            CloseInteractions();
            previousScale = Time.timeScale > 0f ? Time.timeScale : 1f;
            screen = ScreenState.Pause;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            status = "";
            GameSaveStore.TryRead(out saved, out _);
        }

        public void ResumeGame()
        {
            preview.Dispose();
            screen = ScreenState.Playing;
            Time.timeScale = previousScale;
            AudioListener.pause = false;
            CursorControl.Refresh(); // back to hidden + locked, whatever the state before pausing
            blockThroughFrame = Time.frameCount;
        }

        private void BeginPlaying()
        {
            hasSession = true;
            previousScale = 1f;
            ResumeGame();
        }

        public GameSaveData CaptureGame()
        {
            return new GameSaveData { scene = gameObject.scene.name,
                playerPosition = player.transform.position, playerRotation = player.ViewRotation,
                inventory = inventory.CaptureState(), weapons = weapon.CaptureState(),
                vehiclePosition = hound.transform.position, vehicleRotation = hound.transform.rotation,
                driving = seat.IsDriving, equipment = hound.CaptureState(), world = world.Capture() };
        }

        public bool SaveGame()
        {
            if (!hasSession || preview.IsVisible) return false;
            GameSaveData data = CaptureGame();
            if (!GameSaveStore.TryWrite(data, out status)) return false;
            saved = data;
            status = "Game saved.";
            return true;
        }

        private void Restore(GameSaveData data)
        {
            world.Restore(data.world);
            inventory.RestoreState(data.inventory);
            weapon.RestoreState(data.weapons);
            hound.RestoreState(data.equipment);
            Rigidbody body = hound.GetComponent<Rigidbody>();
            body.position = data.vehiclePosition;
            body.rotation = data.vehicleRotation;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            hound.transform.SetPositionAndRotation(data.vehiclePosition, data.vehicleRotation);
            player.RestorePose(data.playerPosition, data.playerRotation);
            Physics.SyncTransforms();
            seat.RestoreDriving(data.driving);
        }

        public void ReturnToMain()
        {
            if (!SaveGame()) return;
            ShowMain();
        }

        private void ShowMain()
        {
            screen = ScreenState.Main;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            preview.Show(hound, hasSession ? hound.CaptureState() : saved != null ? saved.equipment : hound.CaptureState());
        }

        public void StartNewGame()
        {
            pendingNew = true;
            pendingLoad = null;
            StartCoroutine(ReloadScene());
        }

        public void LoadGame()
        {
            if (!GameSaveStore.TryRead(out var data, out status)) return;
            pendingLoad = data;
            pendingNew = false;
            StartCoroutine(ReloadScene());
        }

        private IEnumerator ReloadScene()
        {
            screen = ScreenState.Loading;
            yield return null;
            preview.Dispose();
            Time.timeScale = 1f;
            AudioListener.pause = false;
            yield return SceneManager.LoadSceneAsync("ExplorationBlockout");
        }

        public void QuitGame()
        {
            if (hasSession && !preview.IsVisible && !SaveGame()) return;
            Time.timeScale = 1f;
            AudioListener.pause = false;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OpenOptions()
        {
            returnScreen = screen;
            screen = ScreenState.Options;
        }

        private void CloseOptions()
        {
            PlayerPrefs.SetFloat("Settings.MasterVolume", volume);
            PlayerPrefs.SetFloat("Settings.LookSensitivity", LookSensitivity);
            PlayerPrefs.SetFloat("Settings.HudScale", HudScale);
            PlayerPrefs.Save();
            screen = returnScreen;
        }

        private void OnDestroy()
        {
            preview.Dispose();
            if (Instance == this) Instance = null;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            if (menuFont != null) Destroy(menuFont);
        }

        private void EnsureStyles()
        {
            if (labelStyle != null) return;
            menuFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Malgun Gothic", "Arial", "Helvetica" }, 24);
            labelStyle = new GUIStyle(GUI.skin.label) { font = menuFont, fontSize = 20, wordWrap = true };
            labelStyle.normal.textColor = new Color(.86f, .89f, .89f);
            titleStyle = new GUIStyle(labelStyle) { fontSize = 46, fontStyle = FontStyle.Bold };
            smallStyle = new GUIStyle(labelStyle) { fontSize = 14 };
            smallStyle.normal.textColor = new Color(.53f, .61f, .64f);
            buttonStyle = new GUIStyle(labelStyle) { fontSize = 23, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(24, 12, 0, 0) };
            buttonStyle.hover.textColor = accent;
            buttonStyle.active.textColor = Color.white;
            buttonStyle.focused.textColor = accent;
        }

        private void Panel(Rect rect, Color color)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private bool Button(Rect rect, string text, bool enabled = true)
        {
            bool hover = rect.Contains(Event.current.mousePosition) && enabled;
            Panel(rect, hover ? new Color(.16f, .19f, .20f) : new Color(.085f, .105f, .12f));
            Panel(new Rect(rect.x, rect.y, hover ? 4f : 2f, rect.height), hover ? accent : new Color(.24f, .29f, .31f));
            bool previous = GUI.enabled;
            GUI.enabled = previous && enabled;
            bool pressed = GUI.Button(rect, text, buttonStyle);
            GUI.enabled = previous;
            return pressed;
        }

        private void OnGUI()
        {
            if (screen == ScreenState.Playing) return;
            EnsureStyles();
            GUI.depth = -1000;
            float scale = Mathf.Min(Screen.width / 1440f, Screen.height / 900f);
            Matrix4x4 oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale, height = Screen.height / scale;
            if (preview.IsVisible) DrawMain(width, height);
            if (screen == ScreenState.Loading)
            {
                Panel(new Rect(0, 0, width, height), ink);
                GUI.Label(new Rect(width / 2 - 180, height / 2 - 30, 360, 60), "Loading...", titleStyle);
            }
            else if (screen != ScreenState.Main)
            {
                Panel(new Rect(0, 0, width, height), new Color(.015f, .02f, .025f, .82f));
                DrawDialog(width, height);
            }
            GUI.matrix = oldMatrix;
        }

        private void DrawMain(float width, float height)
        {
            float leftWidth = width * .34f;
            Panel(new Rect(0, 0, leftWidth, height), new Color(ink.r, ink.g, ink.b, .91f));
            Panel(new Rect(leftWidth - 1, 40, 1, height - 80), new Color(.24f, .28f, .29f));
            float x = 54f, y = height * .16f, buttonWidth = leftWidth - 108f;
            GUI.Label(new Rect(x, y, buttonWidth, 25), "A L P H A   P R O J E C T", smallStyle);
            GUI.Label(new Rect(x - 3, y + 38, buttonWidth + 10, 80), "HOUND", titleStyle);
            Panel(new Rect(x, y + 123, 44, 3), accent);
            GUI.Label(new Rect(x, y + 150, buttonWidth, 50), "Build a place to return to.", labelStyle);
            y += 242;
            bool interactive = screen == ScreenState.Main;
            bool oldEnabled = GUI.enabled;
            GUI.enabled = interactive;
            if (hasSession)
            {
                if (Button(new Rect(x, y, buttonWidth, 58), "Continue")) ResumeGame();
                y += 70;
            }
            if (Button(new Rect(x, y, buttonWidth, 58), "New Game"))
            {
                if (saved != null || hasSession) { returnScreen = ScreenState.Main; screen = ScreenState.ConfirmNew; }
                else StartNewGame();
            }
            y += 70;
            if (Button(new Rect(x, y, buttonWidth, 58), "Load Game", saved != null)) LoadGame();
            y += 70;
            if (Button(new Rect(x, y, buttonWidth, 58), "Options")) OpenOptions();
            y += 70;
            if (Button(new Rect(x, y, buttonWidth, 58), "Quit")) QuitGame();
            GUI.enabled = oldEnabled;
            GUI.Label(new Rect(x, height - 67, buttonWidth, 60), !string.IsNullOrEmpty(status)
                ? status : saved == null ? "No saved game" : SaveLabel(), smallStyle);
            float infoX = leftWidth + 60f;
            Panel(new Rect(infoX - 18, 44, 285, 110), new Color(ink.r, ink.g, ink.b, .7f));
            GUI.Label(new Rect(infoX, 58, 500, 25), "FIELD VEHICLE   /   01", smallStyle);
            GUI.Label(new Rect(infoX, 87, 500, 65), "HOUND", titleStyle);
            Panel(new Rect(infoX - 18, height - 137, width - infoX - 30, 115), new Color(ink.r, ink.g, ink.b, .78f));
            GUI.Label(new Rect(infoX, height - 122, width - infoX - 50, 26), hasSession ? "CURRENT LOADOUT" : saved != null ? "SAVED LOADOUT" : "READY TO DEPART", smallStyle);
            var equipment = hasSession ? hound.CaptureState() : saved?.equipment;
            string equipmentText = equipment == null ? "Stock configuration" : EquipmentLabel(equipment);
            GUI.Label(new Rect(infoX, height - 86, width - infoX - 50, 55), equipmentText, labelStyle);
        }

        private static string EquipmentLabel(HoundV3Customization.EquipmentState state)
        {
            var parts = new List<string>();
            if (state.windowArmor) parts.Add("Window armor");
            if (state.frontArmor) parts.Add("Front armor");
            if (state.frontBumper) parts.Add("Front bumper");
            if (state.backBumper) parts.Add("Rear bumper");
            if (state.bullBar) parts.Add("Bull bar");
            if (state.roofLight) parts.Add("Roof lights");
            if (state.basicGrill) parts.Add("Grille");
            if (state.engineLevel > 0) parts.Add(GameLanguage.T("엔진 ", "Engine T") + state.engineLevel
                + GameLanguage.T("단계", ""));
            return parts.Count == 0 ? "Stock configuration" : string.Join("   /   ", parts);
        }

        private string SaveLabel() => saved != null && DateTime.TryParse(saved.savedUtc, out var date)
            ? "Last saved  " + date.ToLocalTime().ToString("yyyy.MM.dd  HH:mm") : "";

        private void DrawDialog(float width, float height)
        {
            float dialogHeight = screen == ScreenState.Pause ? 630f : screen == ScreenState.Options ? 795f : 480f;
            Rect box = new Rect((width - 500) / 2, (height - dialogHeight) / 2, 500, dialogHeight);
            Panel(box, ink);
            Panel(new Rect(box.x, box.y, box.width, 3), accent);
            float x = box.x + 38, y = box.y + 32, w = box.width - 76;
            GUI.Label(new Rect(x, y, w, 60), screen == ScreenState.Pause ? "Paused"
                : screen == ScreenState.Options ? "Options" : screen == ScreenState.ConfirmNew ? "New Game" : "Load Game", titleStyle);
            y += 90;
            if (screen == ScreenState.Pause)
            {
                if (Button(new Rect(x, y, w, 54), "Resume")) ResumeGame(); y += 66;
                if (Button(new Rect(x, y, w, 54), "Save Game")) SaveGame(); y += 66;
                if (Button(new Rect(x, y, w, 54), "Load Game", saved != null))
                { returnScreen = ScreenState.Pause; screen = ScreenState.ConfirmLoad; } y += 66;
                if (Button(new Rect(x, y, w, 54), "Options")) OpenOptions(); y += 66;
                if (Button(new Rect(x, y, w, 54), "Save & Main Menu")) ReturnToMain(); y += 72;
                GUI.Label(new Rect(x, y, w, 60), string.IsNullOrEmpty(status) ? "ESC  /  Return to game\n" + SaveLabel() : status, smallStyle);
            }
            else if (screen == ScreenState.Options)
            {
                GUI.Label(new Rect(x, y, w, 32), "Master volume  " + Mathf.RoundToInt(volume * 100) + "%", labelStyle);
                volume = GUI.HorizontalSlider(new Rect(x, y + 48, w, 25), volume, 0f, 1f);
                AudioListener.volume = volume;
                y += 100;
                GUI.Label(new Rect(x, y, w, 32), "Mouse sensitivity  " + LookSensitivity.ToString("0.0"), labelStyle);
                LookSensitivity = GUI.HorizontalSlider(new Rect(x, y + 48, w, 25), LookSensitivity, .25f, 2.5f);
                y += 105;
                GUI.Label(new Rect(x, y, w, 32), GameLanguage.T("UI 크기  ", "UI size  ")
                    + Mathf.RoundToInt(HudScale * 100) + "%", labelStyle);
                HudScale = Mathf.Round(GUI.HorizontalSlider(new Rect(x, y + 48, w, 25), HudScale, .6f, 1.6f) * 20f) / 20f;
                y += 105;
                GUI.Label(new Rect(x, y, w, 32), "Language  /  언어", labelStyle);
                float half = (w - 12f) * .5f;
                bool korean = GameLanguage.IsKorean;
                if (Button(new Rect(x, y + 40, half, 48), (korean ? "> " : "") + "한국어"))
                    GameLanguage.Current = GameLanguageId.Korean;
                if (Button(new Rect(x + half + 12f, y + 40, half, 48), (!korean ? "> " : "") + "English"))
                    GameLanguage.Current = GameLanguageId.English;
                y += 110;
                GUI.Label(new Rect(x, y, w, 32), GameLanguage.T("시야 거리  ", "View distance  ")
                    + ViewDistance.LevelName(ViewDistance.Level) + "  (" + Mathf.RoundToInt(ViewDistance.Meters) + "m)", labelStyle);
                float quarter = (w - 36f) * .25f;
                for (int i = 0; i < 4; i++)
                    if (Button(new Rect(x + i * (quarter + 12f), y + 40, quarter, 48),
                        (ViewDistance.Level == i ? "> " : "") + ViewDistance.LevelName(i)))
                        ViewDistance.Level = i;
                y += 110;
                if (Button(new Rect(x, y, w, 54), "Apply & Back")) CloseOptions();
            }
            else
            {
                GUI.Label(new Rect(x, y, w, 110), screen == ScreenState.ConfirmNew
                    ? "Start a new journey?\nYour current save will be replaced."
                    : "Load your last save?\nUnsaved progress will be lost.", labelStyle);
                y += 145;
                if (Button(new Rect(x, y, w, 54), "Confirm"))
                { if (screen == ScreenState.ConfirmNew) StartNewGame(); else LoadGame(); }
                y += 66;
                if (Button(new Rect(x, y, w, 54), "Cancel")) screen = returnScreen;
                if (!string.IsNullOrEmpty(status)) GUI.Label(new Rect(x, y + 60, w, 50), status, smallStyle);
            }
        }
    }
}
