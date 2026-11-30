using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    public sealed class HoundGarageStation : MonoBehaviour
    {
        private enum GarageTab { Main, Armor, Bumpers, Engine }
        private const int BasicBumperScrapCost = 3;
        private const int BullBarScrapCost = 5;
        private const int FrontArmorScrapCost = 7;
        private const int WindowArmorScrapCost = 6;
        // Engine tier costs (tier 1, 2, 3), set by the user.
        private static readonly int[] EngineScrapCosts = { 5, 10, 13 };
        private static readonly string[] EngineTopSpeedText = { "+30%", "+65%", "+100%" };

        [SerializeField] private Transform parkingSpot;
        [SerializeField] private HoundV2DriverSeat driverSeat;
        [SerializeField] private HoundV3Customization customization;
        [SerializeField, Min(1f)] private float enterDistance = 12f;

        private Rigidbody vehicleBody;
        private PrototypeInventory inventory;
        private CollisionDetectionMode previousCollisionMode;
        private bool garageOpen;
        private GarageTab selectedTab;
        private string status = "";
        private float statusUntil;

        public bool IsOpen => garageOpen;
        // True while any garage menu is open; other HUD scripts hide themselves.
        public static bool AnyOpen { get; private set; }

        public static bool PointerIsOverMenu(Vector2 screenPosition)
        {
            float scale = Mathf.Clamp(Screen.height / 900f, 1f, 2f);
            // Left-centre, so it does not overlap the quest tracker (top-right).
            Rect panel = new Rect(28f * scale,
                (Screen.height - 405f * scale) * 0.5f, 430f * scale, 405f * scale);
            return panel.Contains(new Vector2(screenPosition.x,
                Screen.height - screenPosition.y));
        }

        public void Configure(Transform spot, HoundV2DriverSeat seat,
            HoundV3Customization vehicleCustomization)
        {
            parkingSpot = spot;
            driverSeat = seat;
            customization = vehicleCustomization;
        }

        private void Awake()
        {
            if (driverSeat == null) driverSeat = FindFirstObjectByType<HoundV2DriverSeat>();
            if (customization == null && driverSeat != null)
                customization = driverSeat.GetComponent<HoundV3Customization>();
            if (driverSeat != null) vehicleBody = driverSeat.GetComponent<Rigidbody>();
            if (driverSeat != null) inventory = driverSeat.DriverInventory;
        }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (garageOpen && Time.timeScale <= 0f)
                Time.timeScale = 1f;
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.eKey.wasPressedThisFrame)
                return;

            if (garageOpen) ExitGarage();
            else if (driverSeat != null && driverSeat.IsDriving) EnterGarage();
        }

        public void EnterGarage()
        {
            if (garageOpen || parkingSpot == null || driverSeat == null
                || !driverSeat.IsDriving || driverSeat.InGarage
                || customization == null || vehicleBody == null)
                return;
            if ((driverSeat.transform.position - parkingSpot.position).sqrMagnitude
                > enterDistance * enterDistance || !IsClosestGarage()) return;

            if (Time.timeScale <= 0f) Time.timeScale = 1f;
            inventory = driverSeat.DriverInventory;
            status = "";
            previousCollisionMode = vehicleBody.collisionDetectionMode;
            driverSeat.SetGarageMode(true);
            vehicleBody.linearVelocity = Vector3.zero;
            vehicleBody.angularVelocity = Vector3.zero;
            vehicleBody.collisionDetectionMode = CollisionDetectionMode.Discrete;
            vehicleBody.isKinematic = true;
            driverSeat.transform.SetPositionAndRotation(
                parkingSpot.position, parkingSpot.rotation);
            Physics.SyncTransforms();
            garageOpen = true;
            AnyOpen = true;
            selectedTab = GarageTab.Main;
        }

        private bool IsClosestGarage()
        {
            float distance = (driverSeat.transform.position - parkingSpot.position).sqrMagnitude;
            foreach (HoundGarageStation other in FindObjectsByType<HoundGarageStation>())
                if (other != this && other.isActiveAndEnabled && other.parkingSpot != null
                    && other.driverSeat == driverSeat
                    && (driverSeat.transform.position - other.parkingSpot.position).sqrMagnitude
                    < distance) return false;
            return true;
        }

        public void ExitGarage()
        {
            if (!garageOpen) return;

            if (driverSeat != null && vehicleBody != null)
            {
                vehicleBody.isKinematic = false;
                vehicleBody.collisionDetectionMode = previousCollisionMode;
                vehicleBody.linearVelocity = Vector3.zero;
                vehicleBody.angularVelocity = Vector3.zero;
            }
            garageOpen = false;
            AnyOpen = false;
            selectedTab = GarageTab.Main;
            if (driverSeat != null) driverSeat.SetGarageMode(false);
        }

        private void OnDisable()
        {
            if (garageOpen) ExitGarage();
        }

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (!garageOpen || customization == null) return;

            float scale = Mathf.Clamp(Screen.height / 900f, 1f, 2f);
            Matrix4x4 previousMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            const float width = 430f;
            Rect panel = new Rect(28f,
                (Screen.height / scale - 405f) * 0.5f, width, 405f);
            GUIStyle title = new GUIStyle(GUI.skin.box)
            {
                fontSize = 22,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            GUIStyle button = new GUIStyle(GUI.skin.button) { fontSize = 17 };
            GUIStyle hint = new GUIStyle(GUI.skin.label) { fontSize = 14 };
            GUI.Box(panel, GUIContent.none);
            GUILayout.BeginArea(new Rect(panel.x + 18f, panel.y + 12f,
                panel.width - 36f, panel.height - 24f));
            GUILayout.Label(selectedTab == GarageTab.Main ? "HOUND GARAGE"
                : selectedTab == GarageTab.Armor ? "ARMOR"
                : selectedTab == GarageTab.Engine ? GameLanguage.T("엔진", "ENGINE") : "BUMPERS",
                title, GUILayout.Height(34f));
            GUILayout.Space(8f);
            if (selectedTab != GarageTab.Main)
                GUILayout.Label("Scrap: " + (inventory != null
                    ? inventory.Count(PrototypeInventory.ItemType.Scrap).ToString() : "unavailable"),
                    hint, GUILayout.Height(22f));
            switch (selectedTab)
            {
                case GarageTab.Main:
                    if (GUILayout.Button(PartLabel("Basic Grill", customization.BasicGrillSelected),
                        button, GUILayout.Height(42f)))
                        customization.SetBasicGrill(!customization.BasicGrillSelected);
                    if (GUILayout.Button(PartLabel("Looptop Light + Burb",
                        customization.LooptopLightSelected), button, GUILayout.Height(42f)))
                        customization.SetLooptopLight(!customization.LooptopLightSelected);
                    if (customization.HasArmorOptions
                        && GUILayout.Button("Armor  >", button, GUILayout.Height(42f)))
                        selectedTab = GarageTab.Armor;
                    if (GUILayout.Button("Bumpers  >", button, GUILayout.Height(42f)))
                        selectedTab = GarageTab.Bumpers;
                    if (GUILayout.Button(GameLanguage.T("엔진", "Engine") + "  ["
                        + customization.EngineLevel + "/" + HoundV3Customization.MaxEngineLevel + "]  >",
                        button, GUILayout.Height(42f)))
                        selectedTab = GarageTab.Engine;
                    break;
                case GarageTab.Engine:
                    DrawEngineTab(button, hint);
                    break;
                case GarageTab.Armor:
                    if (GUILayout.Button("<  Back", button, GUILayout.Height(36f)))
                        selectedTab = GarageTab.Main;
                    if (GUILayout.Button(PartLabel("Window Armor",
                        customization.WindowArmorSelected, customization.WindowArmorOwned, WindowArmorScrapCost),
                        button, GUILayout.Height(42f)))
                    {
                        bool selected = customization.WindowArmorSelected;
                        if (selected || customization.WindowArmorOwned || TrySpendScrap(WindowArmorScrapCost))
                            customization.SetWindowArmor(!selected);
                    }
                    if (GUILayout.Button(PartLabel("Front Grill Armor + Light",
                        customization.FrontGrillArmorSelected, customization.FrontGrillArmorOwned, FrontArmorScrapCost),
                        button, GUILayout.Height(42f)))
                    {
                        bool selected = customization.FrontGrillArmorSelected;
                        if (selected || customization.FrontGrillArmorOwned || TrySpendScrap(FrontArmorScrapCost))
                            customization.SetFrontGrillArmor(!selected);
                    }
                    break;
                case GarageTab.Bumpers:
                    if (GUILayout.Button("<  Back", button, GUILayout.Height(36f)))
                        selectedTab = GarageTab.Main;
                    if (customization.HasFrontBumperOptions)
                    {
                        if (GUILayout.Button(PartLabel("Basic Front Bumper",
                            customization.BasicFrontBumperSelected, customization.BasicFrontBumperOwned, BasicBumperScrapCost),
                            button, GUILayout.Height(42f)))
                        {
                            bool selected = customization.BasicFrontBumperSelected;
                            if (selected || customization.BasicFrontBumperOwned || TrySpendScrap(BasicBumperScrapCost))
                                customization.SetBasicFrontBumper(!selected);
                        }
                        if (GUILayout.Button(PartLabel("Bull Bar",
                            customization.BullBarSelected, customization.BullBarOwned, BullBarScrapCost),
                            button, GUILayout.Height(42f)))
                        {
                            bool selected = customization.BullBarSelected;
                            if (selected || customization.BullBarOwned || TrySpendScrap(BullBarScrapCost))
                                customization.SetBullBar(!selected);
                        }
                    }
                    if (GUILayout.Button(PartLabel("Basic Back Bumper",
                        customization.BasicBackBumperSelected, customization.BasicBackBumperOwned, BasicBumperScrapCost),
                        button, GUILayout.Height(42f)))
                    {
                        bool selected = customization.BasicBackBumperSelected;
                        if (selected || customization.BasicBackBumperOwned || TrySpendScrap(BasicBumperScrapCost))
                            customization.SetBasicBackBumper(!selected);
                    }
                    break;
            }
            if (Time.unscaledTime < statusUntil)
                GUILayout.Label(status, hint, GUILayout.Height(22f));
            GUILayout.Space(8f);
            GUILayout.Label("Drag outside menu: orbit    Wheel: zoom", hint,
                GUILayout.Height(22f));
            if (GUILayout.Button("Finish / Exit Garage (E)", button,
                GUILayout.Height(42f)))
                ExitGarage();
            GUILayout.EndArea();
            GUI.matrix = previousMatrix;
        }

        private void DrawEngineTab(GUIStyle button, GUIStyle hint)
        {
            if (GUILayout.Button(GameLanguage.T("<  뒤로", "<  Back"), button, GUILayout.Height(36f)))
                selectedTab = GarageTab.Main;
            int level = customization.EngineLevel;
            int max = HoundV3Customization.MaxEngineLevel;
            GUILayout.Label(GameLanguage.T("엔진 단계: ", "Engine tier: ") + level + " / " + max
                + (level > 0 ? GameLanguage.T("    최고 속도 ", "    Top speed ")
                    + EngineTopSpeedText[level - 1] : ""), hint, GUILayout.Height(22f));
            if (level >= max)
            {
                GUILayout.Label(GameLanguage.T("최대 단계까지 업그레이드했습니다.",
                    "Engine is fully upgraded."), hint, GUILayout.Height(22f));
                return;
            }
            int cost = EngineScrapCosts[level];
            string label = GameLanguage.T("엔진 ", "Engine Tier ") + (level + 1)
                + GameLanguage.T("단계 업그레이드", " Upgrade")
                + "  (" + GameLanguage.T("최고 속도 ", "top speed ") + EngineTopSpeedText[level] + ")"
                + "\n" + GameLanguage.T("고철 ", "Scrap ") + cost;
            if (GUILayout.Button(label, button, GUILayout.Height(52f)) && TrySpendScrap(cost))
            {
                customization.SetEngineLevel(level + 1);
                status = GameLanguage.T("엔진 " + (level + 1) + "단계 장착 완료 (고철 " + cost + " 사용)",
                    "Engine tier " + (level + 1) + " installed (used Scrap " + cost + ")");
                statusUntil = Time.unscaledTime + 3f;
            }
        }

        private static string PartLabel(string name, bool selected) =>
            name + "    [" + (selected ? "ON" : "OFF") + "]";

        // Bought parts show no price: switching them on/off again is free.
        private static string PartLabel(string name, bool selected, bool owned, int scrapCost) =>
            PartLabel(name, selected) + (selected ? ""
                : owned ? "    " + GameLanguage.T("보유", "Owned") : "    Scrap " + scrapCost);

        private bool TrySpendScrap(int amount)
        {
            int available = inventory != null
                ? inventory.Count(PrototypeInventory.ItemType.Scrap) : 0;
            if (available < amount)
            {
                status = GameLanguage.T("고철 " + amount + "개 필요 (보유 " + available + ")",
                    "Need Scrap " + amount + " (have " + available + ")");
                statusUntil = Time.unscaledTime + 3f;
                return false;
            }
            if (inventory.Take(PrototypeInventory.ItemType.Scrap, amount) != amount)
                return false;
            status = "Used Scrap " + amount;
            statusUntil = Time.unscaledTime + 2f;
            return true;
        }
    }
}
