using UnityEngine;

namespace AlphaProject
{
    public sealed class HoundV3Customization : MonoBehaviour
    {
        [System.Serializable]
        public sealed class EquipmentState
        {
            public bool basicGrill, backBumper, roofLight, windowArmor, frontArmor, frontBumper, bullBar;
            // Engine upgrade tier 0-3 (bought with scrap in the garage). Old saves read as 0.
            public int engineLevel;
            // Parts already paid for with scrap. Toggling an owned part back on is free.
            // Old saves read these as false; RestoreState also treats equipped parts as owned.
            public bool ownedBackBumper, ownedWindowArmor, ownedFrontArmor, ownedFrontBumper, ownedBullBar;
        }

        public const int MaxEngineLevel = 3;

        public EquipmentState CaptureState() => new EquipmentState
        {
            basicGrill = basicGrillSelected, backBumper = basicBackBumperSelected,
            roofLight = looptopLightSelected, windowArmor = windowArmorSelected,
            frontArmor = frontGrillArmorSelected, frontBumper = basicFrontBumperSelected,
            bullBar = bullBarSelected, engineLevel = engineLevel,
            ownedBackBumper = backBumperOwned, ownedWindowArmor = windowArmorOwned,
            ownedFrontArmor = frontArmorOwned, ownedFrontBumper = frontBumperOwned,
            ownedBullBar = bullBarOwned
        };

        public void RestoreState(EquipmentState state)
        {
            if (state == null) return;
            basicGrillSelected = state.basicGrill;
            basicBackBumperSelected = state.backBumper;
            looptopLightSelected = state.roofLight;
            windowArmorSelected = state.windowArmor;
            frontGrillArmorSelected = state.frontArmor;
            basicFrontBumperSelected = state.frontBumper;
            bullBarSelected = state.bullBar;
            engineLevel = Mathf.Clamp(state.engineLevel, 0, MaxEngineLevel);
            backBumperOwned = state.ownedBackBumper;
            windowArmorOwned = state.ownedWindowArmor;
            frontArmorOwned = state.ownedFrontArmor;
            frontBumperOwned = state.ownedFrontBumper;
            bullBarOwned = state.ownedBullBar;
            MarkSelectedPartsOwned();
            Apply();
        }

        [SerializeField] private GameObject basicGrill;
        [SerializeField] private GameObject coolerLine;
        [SerializeField] private GameObject basicBackBumper;
        [SerializeField] private GameObject looptopLight;
        [SerializeField] private GameObject looptopLightBurb;
        [SerializeField] private GameObject[] windowArmor;
        [SerializeField] private GameObject frontGrillArmor;
        [SerializeField] private GameObject frontArmorLight;
        [SerializeField] private GameObject frontArmorAccessory;
        [SerializeField] private GameObject basicFrontBumper;
        [SerializeField] private GameObject basicFrontBumperProtector;
        [SerializeField] private GameObject bullBar;

        [SerializeField] private bool basicGrillSelected;
        [SerializeField] private bool basicBackBumperSelected;
        [SerializeField] private bool looptopLightSelected;
        [SerializeField] private bool windowArmorSelected;
        [SerializeField] private bool frontGrillArmorSelected;
        [SerializeField] private bool basicFrontBumperSelected;
        [SerializeField] private bool bullBarSelected;
        [SerializeField, Range(0, MaxEngineLevel)] private int engineLevel;

        private bool backBumperOwned, windowArmorOwned, frontArmorOwned, frontBumperOwned, bullBarOwned;

        public bool BasicGrillSelected => basicGrillSelected;
        public bool BasicBackBumperSelected => basicBackBumperSelected;
        public bool LooptopLightSelected => looptopLightSelected;
        public bool WindowArmorSelected => windowArmorSelected;
        public bool FrontGrillArmorSelected => frontGrillArmorSelected;
        public bool BasicFrontBumperSelected => basicFrontBumperSelected;
        public bool BullBarSelected => bullBarSelected;
        public int EngineLevel => engineLevel;
        public bool BasicBackBumperOwned => backBumperOwned;
        public bool WindowArmorOwned => windowArmorOwned;
        public bool FrontGrillArmorOwned => frontArmorOwned;
        public bool BasicFrontBumperOwned => frontBumperOwned;
        public bool BullBarOwned => bullBarOwned;
        public bool HasArmorOptions => frontGrillArmor != null
            || (windowArmor != null && windowArmor.Length > 0);
        public bool HasFrontBumperOptions => basicFrontBumper != null || bullBar != null;

        public void Configure(GameObject grill, GameObject line, GameObject bumper,
            GameObject roofLight, GameObject roofBulb)
        {
            basicGrill = grill;
            coolerLine = line;
            basicBackBumper = bumper;
            looptopLight = roofLight;
            looptopLightBurb = roofBulb;
            Apply();
        }

        public void ConfigureV4Options(GameObject[] windows, GameObject grillArmor,
            GameObject armorLight, GameObject armorAccessory, GameObject frontBumper,
            GameObject frontBumperProtector, GameObject frontBullBar)
        {
            windowArmor = windows;
            frontGrillArmor = grillArmor;
            frontArmorLight = armorLight;
            frontArmorAccessory = armorAccessory;
            basicFrontBumper = frontBumper;
            basicFrontBumperProtector = frontBumperProtector;
            bullBar = frontBullBar;
            Apply();
        }

        private void Awake()
        {
            MarkSelectedPartsOwned();
            Apply();
        }

        // Anything currently fitted counts as bought (scene defaults, old saves).
        private void MarkSelectedPartsOwned()
        {
            backBumperOwned |= basicBackBumperSelected;
            windowArmorOwned |= windowArmorSelected;
            frontArmorOwned |= frontGrillArmorSelected;
            frontBumperOwned |= basicFrontBumperSelected;
            bullBarOwned |= bullBarSelected;
        }

        public void SetBasicGrill(bool selected)
        {
            basicGrillSelected = selected;
            Apply();
        }

        public void SetBasicBackBumper(bool selected)
        {
            basicBackBumperSelected = selected;
            MarkSelectedPartsOwned();
            Apply();
        }

        public void SetLooptopLight(bool selected)
        {
            looptopLightSelected = selected;
            Apply();
        }

        public void SetWindowArmor(bool selected)
        {
            windowArmorSelected = selected;
            MarkSelectedPartsOwned();
            Apply();
        }

        public void SetFrontGrillArmor(bool selected)
        {
            frontGrillArmorSelected = selected;
            MarkSelectedPartsOwned();
            Apply();
        }

        public void SetBasicFrontBumper(bool selected)
        {
            basicFrontBumperSelected = selected;
            MarkSelectedPartsOwned();
            Apply();
        }

        public void SetBullBar(bool selected)
        {
            bullBarSelected = selected;
            MarkSelectedPartsOwned();
            Apply();
        }

        public void SetEngineLevel(int level)
        {
            engineLevel = Mathf.Clamp(level, 0, MaxEngineLevel);
            Apply();
        }

        private void Apply()
        {
            HoundV2Controller controller = GetComponent<HoundV2Controller>();
            if (controller != null) controller.SetEngineLevel(engineLevel);
            if (basicGrill != null) basicGrill.SetActive(basicGrillSelected);
            if (coolerLine != null) coolerLine.SetActive(!basicGrillSelected);
            if (basicBackBumper != null) basicBackBumper.SetActive(basicBackBumperSelected);
            if (looptopLight != null) looptopLight.SetActive(looptopLightSelected);
            if (looptopLightBurb != null) looptopLightBurb.SetActive(looptopLightSelected);
            if (windowArmor != null)
                foreach (GameObject panel in windowArmor)
                    if (panel != null) panel.SetActive(windowArmorSelected);
            if (frontGrillArmor != null) frontGrillArmor.SetActive(frontGrillArmorSelected);
            if (frontArmorLight != null) frontArmorLight.SetActive(frontGrillArmorSelected);
            if (frontArmorAccessory != null) frontArmorAccessory.SetActive(frontGrillArmorSelected);
            if (basicFrontBumper != null) basicFrontBumper.SetActive(basicFrontBumperSelected);
            if (basicFrontBumperProtector != null)
                basicFrontBumperProtector.SetActive(basicFrontBumperSelected);
            if (bullBar != null) bullBar.SetActive(bullBarSelected);
        }
    }
}
