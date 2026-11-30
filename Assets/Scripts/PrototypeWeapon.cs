using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    [DefaultExecutionOrder(100)]
    public sealed class PrototypeWeapon : MonoBehaviour
    {
        [System.Serializable]
        public sealed class WeaponSlot
        {
            public string displayName;
            public GameObject firstPersonModel;
            public GameObject thirdPersonModel;
            public Transform firstPersonMuzzle;
            public Transform thirdPersonMuzzle;
            public float roundsPerSecond = 5f;
            public int magazineSize = 30;
            public float reloadSeconds = 1.5f;
            public float damage = 25f;
            public bool twoHanded = true;
            public PrototypeInventory.ItemType reserveAmmo = PrototypeInventory.ItemType.RifleAmmo;
            public float precisionFieldOfView = 50f;
        }

        [SerializeField] private Camera aimCamera;
        [SerializeField] private FirstPersonController viewController;
        [SerializeField] private GameObject firstPersonModel;
        [SerializeField] private GameObject thirdPersonModel;
        [SerializeField] private Transform firstPersonMuzzle;
        [SerializeField] private Transform thirdPersonMuzzle;
        [SerializeField, Min(0.1f)] private float roundsPerSecond = 5f;
        [SerializeField, Min(1f)] private float range = 100f;
        [SerializeField, Min(1)] private int magazineSize = 30;
        [SerializeField, Min(0.1f)] private float reloadSeconds = 1.5f;
        [SerializeField, Min(1f)] private float damage = 25f;
        [SerializeField, Min(1f)] private float aimPoseSpeed = 8f;
        [SerializeField] private WeaponSlot[] loadout;
        [SerializeField] private int activeSlot;

        private int ammunition;
        private float nextShotTime;
        private float reloadEndTime = -1f;
        private float recoil;
        private float aimBlend;
        private Vector3 firstPersonRestPosition;
        private Vector3 firstPersonAimPosition;
        private Quaternion firstPersonAimRotation = Quaternion.identity;
        // Distance from the eye to the rear sight while aiming down the sights.
        private const float RifleSightDistance = 0.22f, PistolSightDistance = 0.36f;
        private readonly System.Collections.Generic.Dictionary<Transform, (Vector3 rear, Vector3 front)> sightLines =
            new System.Collections.Generic.Dictionary<Transform, (Vector3, Vector3)>();
        private Vector3 thirdPersonRestPosition;
        private Quaternion firstPersonRestRotation;
        private Quaternion thirdPersonRestRotation;
        private bool pendingFire;
        private bool pendingThirdPersonFire;
        private bool inVehicle;
        private int[] slotAmmunition;
        private bool[] ownedSlots;
        // Loadout: three equip slots (keys 1-3, Tab wheel) holding loadout indices; -1 = empty.
        // Owned weapons that are not equipped stay in storage. Edited in the L loadout window.
        public const int EquipCount = 3;
        private int[] equipped;
        private bool holstered; // the active weapon was taken out of the loadout and nothing else is equipped
        private WeaponPickup nearbyWeapon;
        private string statusMessage;
        private float statusUntil;
        private PrototypeInventory inventory;
        private static Material tracerMaterial;
        private float reloadStartTime;
        private float equipUntil;
        private float dryFireAt;
        private readonly System.Collections.Generic.Dictionary<Transform, Pose> restPoses =
            new System.Collections.Generic.Dictionary<Transform, Pose>();
        private bool IsPistol => loadout != null && activeSlot < loadout.Length
            && loadout[activeSlot] != null && !loadout[activeSlot].twoHanded;
        private string WeaponSoundSuffix => IsPistol ? "Pistol" : "Rifle";
        // False while the player owns no weapon yet (open world start: the pistol comes from the quest giver).
        public bool HasEquippedWeapon => ownedSlots == null || (!holstered && activeSlot >= 0
            && activeSlot < ownedSlots.Length && ownedSlots[activeSlot]);

        [System.Serializable]
        public sealed class SaveState
        {
            public int activeSlot;
            public int ammunition;
            public int[] rounds;
            public bool[] owned;
            public int[] equipped;
            // Workbench mods: ModPartCount levels per loadout weapon (absent in older saves).
            public int[] mods;
        }

        public SaveState CaptureState()
        {
            if (loadout != null && loadout.Length > 0
                && (slotAmmunition == null || slotAmmunition.Length != loadout.Length))
            {
                slotAmmunition = new int[loadout.Length];
                for (int i = 0; i < loadout.Length; i++)
                    slotAmmunition[i] = loadout[i] != null ? SlotMagazine(i) : 0;
            }
            if (slotAmmunition != null && activeSlot >= 0 && activeSlot < slotAmmunition.Length)
                slotAmmunition[activeSlot] = ammunition;
            return new SaveState { activeSlot = activeSlot, ammunition = ammunition,
                rounds = slotAmmunition != null ? (int[])slotAmmunition.Clone() : null,
                owned = ownedSlots != null ? (bool[])ownedSlots.Clone() : null,
                equipped = EnsureEquipped() ? (int[])equipped.Clone() : null,
                mods = modLevels != null ? (int[])modLevels.Clone() : null };
        }

        public void RestoreState(SaveState state)
        {
            if (state == null) return;
            // Mods first, so the restored magazines are clamped to the modded capacity.
            modLevels = loadout != null && state.mods != null && state.mods.Length == loadout.Length * ModPartCount
                ? (int[])state.mods.Clone() : null;
            if (modLevels != null)
                for (int i = 0; i < modLevels.Length; i++) modLevels[i] = Mathf.Clamp(modLevels[i], 0, MaxModLevel);
            if (loadout != null && state.rounds != null && state.owned != null
                && state.rounds.Length == loadout.Length && state.owned.Length == loadout.Length)
            {
                slotAmmunition = (int[])state.rounds.Clone();
                ownedSlots = (bool[])state.owned.Clone();
                // Older saves have no loadout: EnsureEquipped fills it from the owned weapons.
                equipped = state.equipped != null && state.equipped.Length == EquipCount
                    ? (int[])state.equipped.Clone() : null;
                EnsureEquipped();
                int wanted = Mathf.Clamp(state.activeSlot, 0, loadout.Length - 1);
                if (EquipPositionOf(wanted) < 0) wanted = FirstEquipped();
                holstered = false;
                if (wanted >= 0)
                {
                    activeSlot = -1; // SelectSlot must not overwrite the saved magazine.
                    SelectSlot(wanted);
                }
                else
                {
                    activeSlot = Mathf.Clamp(state.activeSlot, 0, loadout.Length - 1);
                    ammunition = Mathf.Clamp(slotAmmunition[activeSlot], 0, SlotMagazine(activeSlot));
                    holstered = ownedSlots[activeSlot];
                    SetAllModelsInactive();
                }
            }
            else ammunition = Mathf.Clamp(state.ammunition, 0, magazineSize);
            reloadEndTime = -1f;
            pendingFire = pendingThirdPersonFire = false;
        }

        // ---- Read-only view for CyberHud (HP/ammo HUD and Tab weapon wheel) ----
        public int SlotCount => loadout != null ? loadout.Length : 0;
        public int ActiveSlot => activeSlot;
        public int Ammunition => ammunition;
        public int MagazineSize => magazineSize;
        public bool IsReloading => reloadEndTime >= 0f;
        public float ReloadProgress => reloadEndTime >= 0f
            ? Mathf.Clamp01((Time.time - reloadStartTime) / Mathf.Max(.01f, reloadSeconds)) : 0f;
        public bool IsInVehicle => inVehicle;
        private bool ValidSlot(int index) => loadout != null && index >= 0 && index < loadout.Length
            && loadout[index] != null;
        public string SlotName(int index) => ValidSlot(index) ? loadout[index].displayName : "";
        public bool IsSlotOwned(int index) => ValidSlot(index)
            && (ownedSlots == null || (index < ownedSlots.Length && ownedSlots[index]));
        public int SlotMagazine(int index) => ValidSlot(index)
            ? ModdedMagazine(loadout[index].magazineSize, ModLevel(index, ModPart.Magazine)) : 0;
        public int SlotRounds(int index)
        {
            if (!ValidSlot(index)) return 0;
            if (index == activeSlot) return ammunition;
            return slotAmmunition != null && index < slotAmmunition.Length
                ? slotAmmunition[index] : SlotMagazine(index);
        }
        public int ReserveRounds(int index) => inventory != null && ValidSlot(index)
            ? inventory.Count(loadout[index].reserveAmmo) : -1;
        public void EquipSlotFromHud(int index)
        {
            if (index == activeSlot && HasEquippedWeapon) return;
            SelectSlot(index);
        }

        // ---- Loadout (L window, keys 1-3 and the Tab wheel) ----
        public float SlotDamage(int index) => ValidSlot(index)
            ? ModdedDamage(loadout[index].damage, ModLevel(index, ModPart.Barrel)) : 0f;
        public float SlotFireRate(int index) => ValidSlot(index) ? loadout[index].roundsPerSecond : 0f;
        public float SlotReloadSeconds(int index) => ValidSlot(index)
            ? ModdedReload(loadout[index].reloadSeconds, ModLevel(index, ModPart.Grip)) : 0f;

        // ---- Workbench gun mods (GunWorkbench). Three parts, tiers 0-3, per loadout weapon. ----
        public enum ModPart { Barrel = 0, Magazine = 1, Grip = 2 }
        public const int ModPartCount = 3;
        public const int MaxModLevel = 3;
        // Tier 0-3 effects (first-pass values chosen for the workbench, not user-set).
        public static readonly float[] BarrelDamageBonus = { 0f, .15f, .30f, .50f };
        public static readonly float[] MagazineCapacityBonus = { 0f, .25f, .50f, 1f };
        public static readonly float[] GripReloadCut = { 0f, .15f, .30f, .45f };
        private int[] modLevels;

        public static float ModdedDamage(float baseDamage, int level) =>
            Mathf.Max(1f, baseDamage * (1f + BarrelDamageBonus[Mathf.Clamp(level, 0, MaxModLevel)]));
        public static int ModdedMagazine(int baseMagazine, int level) =>
            Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(1, baseMagazine) * (1f + MagazineCapacityBonus[Mathf.Clamp(level, 0, MaxModLevel)])));
        public static float ModdedReload(float baseSeconds, int level) =>
            Mathf.Max(.1f, baseSeconds * (1f - GripReloadCut[Mathf.Clamp(level, 0, MaxModLevel)]));

        public float BaseSlotDamage(int index) => ValidSlot(index) ? loadout[index].damage : 0f;
        public int BaseSlotMagazine(int index) => ValidSlot(index) ? Mathf.Max(1, loadout[index].magazineSize) : 0;
        public float BaseSlotReloadSeconds(int index) => ValidSlot(index) ? loadout[index].reloadSeconds : 0f;

        public int ModLevel(int index, ModPart part)
        {
            int at = index * ModPartCount + (int)part;
            return modLevels != null && index >= 0 && at >= 0 && at < modLevels.Length ? modLevels[at] : 0;
        }

        // Sets a mod tier on an owned weapon. The weapon in hand gets the new stats at once.
        public bool SetModLevel(int index, ModPart part, int level)
        {
            if (!ValidSlot(index) || !IsSlotOwned(index)) return false;
            if (modLevels == null || modLevels.Length != loadout.Length * ModPartCount)
                modLevels = new int[loadout.Length * ModPartCount];
            modLevels[index * ModPartCount + (int)part] = Mathf.Clamp(level, 0, MaxModLevel);
            if (index == activeSlot)
            {
                magazineSize = SlotMagazine(index);
                reloadSeconds = Mathf.Max(.1f, SlotReloadSeconds(index));
                damage = Mathf.Max(1f, SlotDamage(index));
                ammunition = Mathf.Clamp(ammunition, 0, magazineSize);
            }
            return true;
        }

        // Muzzle of the preview model (third person if there is one), for the workbench view.
        public Transform SlotPreviewMuzzle(int index)
        {
            if (!ValidSlot(index)) return null;
            WeaponSlot slot = loadout[index];
            return slot.thirdPersonModel != null ? slot.thirdPersonMuzzle : slot.firstPersonMuzzle;
        }
        public bool SlotTwoHanded(int index) => ValidSlot(index) && loadout[index].twoHanded;
        public float SlotAimFieldOfView(int index) => ValidSlot(index) ? loadout[index].precisionFieldOfView : 50f;
        public PrototypeInventory.ItemType SlotAmmoType(int index) => ValidSlot(index)
            ? loadout[index].reserveAmmo : PrototypeInventory.ItemType.RifleAmmo;
        public GameObject SlotPreviewModel(int index) => !ValidSlot(index) ? null
            : loadout[index].thirdPersonModel != null ? loadout[index].thirdPersonModel : loadout[index].firstPersonModel;

        // Loadout index in equip slot pos (0-2), or -1 when that slot is empty.
        public int EquippedLoadoutIndex(int pos)
        {
            if (!EnsureEquipped() || pos < 0 || pos >= EquipCount) return -1;
            return equipped[pos];
        }

        // Equip slot (0-2) that holds this loadout weapon, or -1 when it is in storage.
        public int EquipPositionOf(int index)
        {
            if (!EnsureEquipped() || index < 0) return -1;
            for (int i = 0; i < EquipCount; i++)
                if (equipped[i] == index) return i;
            return -1;
        }

        // Puts an owned weapon into equip slot pos. A weapon already in another slot swaps places.
        public bool AssignEquip(int pos, int index)
        {
            if (!EnsureEquipped() || pos < 0 || pos >= EquipCount || !IsSlotOwned(index)) return false;
            int from = EquipPositionOf(index);
            if (from == pos) return true;
            if (from >= 0) equipped[from] = equipped[pos];
            equipped[pos] = index;
            AfterLoadoutChange();
            return true;
        }

        public void ClearEquip(int pos)
        {
            if (!EnsureEquipped() || pos < 0 || pos >= EquipCount || equipped[pos] < 0) return;
            equipped[pos] = -1;
            AfterLoadoutChange();
        }

        private void SelectEquipped(int pos)
        {
            int index = EquippedLoadoutIndex(pos);
            if (index < 0)
            {
                ShowStatus(GameLanguage.T("슬롯 " + (pos + 1) + " 비어 있음 - L: 로드아웃",
                    "Slot " + (pos + 1) + " empty - L: Loadout"));
                return;
            }
            if (index == activeSlot && HasEquippedWeapon) return;
            SelectSlot(index);
        }

        private int FirstEquipped()
        {
            if (!EnsureEquipped()) return -1;
            for (int i = 0; i < EquipCount; i++)
                if (equipped[i] >= 0) return equipped[i];
            return -1;
        }

        // Keeps the hands in line with the loadout: an unequipped weapon is put away.
        private void AfterLoadoutChange()
        {
            if (HasEquippedWeapon && EquipPositionOf(activeSlot) >= 0) return;
            int next = FirstEquipped();
            if (next >= 0)
            {
                holstered = false;
                SelectSlot(next);
                return;
            }
            if (!HasEquippedWeapon) return;
            if (slotAmmunition != null && activeSlot >= 0 && activeSlot < slotAmmunition.Length)
                slotAmmunition[activeSlot] = ammunition;
            reloadEndTime = -1f;
            pendingFire = false;
            holstered = true;
            SetAllModelsInactive();
        }

        // Adds a newly owned weapon to the first free equip slot. -1 = loadout full (stays in storage).
        private int AutoEquip(int index)
        {
            if (!EnsureEquipped()) return -1;
            int existing = EquipPositionOf(index);
            if (existing >= 0) return existing;
            for (int i = 0; i < EquipCount; i++)
                if (equipped[i] < 0) { equipped[i] = index; return i; }
            return -1;
        }

        // Builds or repairs the equip slots. Default: owned weapons in loadout order.
        private bool EnsureEquipped()
        {
            if (loadout == null || loadout.Length == 0) return false;
            if (equipped == null || equipped.Length != EquipCount)
            {
                equipped = new int[EquipCount];
                for (int i = 0; i < EquipCount; i++) equipped[i] = -1;
                int next = 0;
                for (int i = 0; i < loadout.Length && next < EquipCount; i++)
                    if (IsSlotOwned(i)) equipped[next++] = i;
                return true;
            }
            for (int i = 0; i < EquipCount; i++)
            {
                int index = equipped[i];
                bool duplicate = false;
                for (int j = 0; j < i; j++) duplicate |= equipped[j] == index;
                if (index < 0 || index >= loadout.Length || !IsSlotOwned(index) || duplicate)
                    equipped[i] = -1;
            }
            return true;
        }

        private void OnAcquired(int index, string verb)
        {
            if (AutoEquip(index) >= 0)
            {
                holstered = false;
                SelectSlot(index);
                ShowStatus(verb + " " + loadout[index].displayName);
            }
            else ShowStatus(verb + " " + loadout[index].displayName + GameLanguage.T(
                " - 보관함으로 (L: 로드아웃)", " - sent to storage (L: Loadout)"));
        }

        public float ThirdPersonAimWeight => !inVehicle && viewController != null && viewController.IsThirdPerson
            ? aimBlend : 0f;

        public GameObject GetInventoryPreviewModel(PrototypeInventory.ItemType item)
        {
            if (loadout == null) return null;
            bool pistol = item == PrototypeInventory.ItemType.Pistol;
            foreach (WeaponSlot slot in loadout)
                if (slot != null && slot.reserveAmmo == (pistol
                    ? PrototypeInventory.ItemType.PistolAmmo : PrototypeInventory.ItemType.RifleAmmo))
                    return slot.thirdPersonModel != null ? slot.thirdPersonModel : slot.firstPersonModel;
            return null;
        }

        public void SetVehicleMode(bool active)
        {
            inVehicle = active;
            pendingFire = false;
            if (active)
            {
                reloadEndTime = -1f;
                SetAllModelsInactive();
            }
        }

        public void ConfigureLoadout(WeaponSlot[] slots)
        {
            loadout = slots;
            InitializeOwnership();
            slotAmmunition = null;
            SelectSlot(activeSlot);
        }

        private void InitializeOwnership()
        {
            if (loadout == null || loadout.Length == 0) return;
            ownedSlots = new bool[loadout.Length];
            equipped = null;
            holstered = false;
            activeSlot = 0;
            for (int i = 0; i < loadout.Length; i++)
                if (loadout[i] != null && loadout[i].displayName == "Pistol")
                {
                    activeSlot = i;
                    break;
                }
            ownedSlots[activeSlot] = true;
        }

        public void Configure(Camera camera, FirstPersonController controller,
            GameObject fpsModel, GameObject tpsModel, Transform fpsMuzzle, Transform tpsMuzzle)
        {
            aimCamera = camera;
            viewController = controller;
            firstPersonModel = fpsModel;
            thirdPersonModel = tpsModel;
            firstPersonMuzzle = fpsMuzzle;
            thirdPersonMuzzle = tpsMuzzle;
            CacheRestPositions();
            SetupSoldierIK();
        }

        private void Awake()
        {
            inventory = GetComponent<PrototypeInventory>();
            if (loadout != null && loadout.Length > 0)
            {
                InitializeOwnership();
                if (AllyNpcBootstrap.PlayerStartsUnarmed(gameObject.scene.name))
                    ownedSlots[activeSlot] = false;
                else SelectSlot(activeSlot);
            }
            else ammunition = magazineSize;
            if (firstPersonModel == null && firstPersonMuzzle != null
                && firstPersonMuzzle.parent != null)
                firstPersonModel = firstPersonMuzzle.parent.gameObject;
            if (thirdPersonModel == null && thirdPersonMuzzle != null
                && thirdPersonMuzzle.parent != null)
                thirdPersonModel = thirdPersonMuzzle.parent.gameObject;
            CacheRestPositions();
            SetupSoldierIK();
        }

        private void SetupSoldierIK()
        {
            if (thirdPersonModel == null || thirdPersonModel.transform.parent == null)
                return;
            Animator soldier = thirdPersonModel.transform.parent.GetComponentInChildren<Animator>(true);
            if (soldier == null) return;
            PrototypeGunIK ik = soldier.GetComponent<PrototypeGunIK>();
            if (ik == null) ik = soldier.gameObject.AddComponent<PrototypeGunIK>();
            bool twoHanded = loadout == null || loadout.Length == 0
                || activeSlot >= loadout.Length || loadout[activeSlot] == null
                || loadout[activeSlot].twoHanded;
            float barrelDirection = thirdPersonMuzzle != null && thirdPersonMuzzle.localPosition.z < 0f
                ? -1f : 1f;
            ik.Configure(this, thirdPersonModel.transform, twoHanded, barrelDirection);
        }

        private void CacheRestPositions()
        {
            if (firstPersonModel != null)
            {
                Transform model = firstPersonModel.transform;
                if (!restPoses.TryGetValue(model, out Pose pose))
                    restPoses[model] = pose = new Pose(model.localPosition, model.localRotation);
                firstPersonRestPosition = pose.position;
                firstPersonRestRotation = pose.rotation;
                // Aim down the sights: tilt the gun so rear sight and front sight lie on the camera's
                // centre ray (where the shot goes), and slide it so that line runs through the middle
                // of the screen.
                if (!sightLines.TryGetValue(model, out var line))
                    sightLines[model] = line = FindSightLine(model);
                Vector3 along = firstPersonRestRotation * (line.front - line.rear);
                firstPersonAimRotation = along.sqrMagnitude > 1e-8f
                    ? Quaternion.FromToRotation(along.normalized, Vector3.forward) * firstPersonRestRotation
                    : firstPersonRestRotation;
                SightInfo(model, out bool pistolModel, out _);
                float eye = pistolModel ? PistolSightDistance : RifleSightDistance;
                firstPersonAimPosition = Vector3.forward * eye - firstPersonAimRotation * line.rear;
                if (aimCamera != null && aimCamera.nearClipPlane > 0.03f) aimCamera.nearClipPlane = 0.03f;
            }
            if (thirdPersonModel != null)
            {
                Transform model = thirdPersonModel.transform;
                if (!restPoses.TryGetValue(model, out Pose pose))
                    restPoses[model] = pose = new Pose(model.localPosition, model.localRotation);
                thirdPersonRestPosition = pose.position;
                thirdPersonRestRotation = pose.rotation;
            }
        }

        // Rear and front sight points in model space. Uses the mesh: highest centre-line point near
        // the muzzle (front post) and over the receiver (rear notch). The M4's peep sight uses its
        // Rear_Sight aperture. Guns without iron sights (sight line tilted more than 2.5 degrees)
        // look straight along the top of the receiver.
        // Which loadout slot owns this first-person model: one-handed (pistol) and barrel direction.
        private void SightInfo(Transform model, out bool pistol, out bool reversed)
        {
            pistol = IsPistol;
            Transform muzzle = firstPersonMuzzle;
            if (loadout != null)
                foreach (WeaponSlot slot in loadout)
                    if (slot != null && slot.firstPersonModel != null && slot.firstPersonModel.transform == model)
                    {
                        pistol = !slot.twoHanded;
                        if (slot.firstPersonMuzzle != null) muzzle = slot.firstPersonMuzzle;
                        break;
                    }
            if (muzzle == null || !muzzle.IsChildOf(model)) muzzle = model.Find("Muzzle");
            reversed = muzzle != null && muzzle.localPosition.z < 0f;
        }

        private (Vector3 rear, Vector3 front) FindSightLine(Transform model)
        {
            SightInfo(model, out bool pistol, out bool reversed);
            float sign = reversed ? -1f : 1f;
            Vector3 fallbackRear = FindSightPoint(model, reversed);
            var fallback = (fallbackRear, fallbackRear + Vector3.forward * sign * 0.3f);

            var points = new System.Collections.Generic.List<Vector3>(4096);
            Matrix4x4 toModel = model.worldToLocalMatrix;
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || filter.name == "Muzzle") continue;
                Matrix4x4 m = toModel * filter.transform.localToWorldMatrix;
                if (mesh.isReadable)
                {
                    foreach (Vector3 v in mesh.vertices) points.Add(m.MultiplyPoint3x4(v));
                }
                else
                {
                    // Not readable (e.g. the pistol pack): top centre-line edges and side extents of each part.
                    Bounds b = mesh.bounds;
                    points.Add(m.MultiplyPoint3x4(new Vector3(b.center.x, b.max.y, b.min.z)));
                    points.Add(m.MultiplyPoint3x4(new Vector3(b.center.x, b.max.y, b.max.z)));
                    points.Add(m.MultiplyPoint3x4(new Vector3(b.center.x, b.max.y, b.center.z)));
                    points.Add(m.MultiplyPoint3x4(new Vector3(b.min.x, b.center.y, b.center.z)));
                    points.Add(m.MultiplyPoint3x4(new Vector3(b.max.x, b.center.y, b.center.z)));
                }
            }
            if (points.Count < 4) return fallback;

            float minZ = float.MaxValue, maxZ = float.MinValue, minX = float.MaxValue, maxX = float.MinValue;
            foreach (Vector3 p in points)
            {
                minZ = Mathf.Min(minZ, p.z * sign); maxZ = Mathf.Max(maxZ, p.z * sign);
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
            }
            float length = Mathf.Max(.01f, maxZ - minZ);
            float centreX = (minX + maxX) * .5f;
            float tolerance = Mathf.Max(.004f, (maxX - minX) * .08f);
            float rearFrom = pistol ? 0f : .2f, rearTo = pistol ? .45f : .58f, frontFrom = pistol ? .6f : .62f;
            bool haveRear = false, haveFront = false;
            Vector3 rear = Vector3.zero, front = Vector3.zero;
            foreach (Vector3 p in points)
            {
                if (Mathf.Abs(p.x - centreX) > tolerance) continue;
                float t = (p.z * sign - minZ) / length;
                if (t >= rearFrom && t <= rearTo && (!haveRear || p.y > rear.y)) { rear = p; haveRear = true; }
                if (t >= frontFrom && t <= .99f && (!haveFront || p.y > front.y)) { front = p; haveFront = true; }
            }
            if (!haveRear) return fallback;
            rear.x = centreX;

            Transform rearSight = FindDeep(model, "Rear_Sight");
            if (rearSight != null && !pistol) { rear = fallbackRear; } // peep aperture, not its top

            if (!haveFront) front = rear + Vector3.forward * sign * .3f;
            front.x = centreX;
            float run = Mathf.Abs(front.z - rear.z);
            if (run < .03f || Mathf.Abs(Mathf.Atan2(front.y - rear.y, run) * Mathf.Rad2Deg) > 2.5f)
                front = new Vector3(rear.x, rear.y, rear.z + sign * Mathf.Max(.1f, run));
            return (rear, front);
        }

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == name) return child;
            return null;
        }

        private Vector3 FindSightPoint(Transform model, bool reversed)
        {
            Transform sight = model.Find("Rear_Sight");
            if (sight == null) sight = model.Find("Pistol_K_Sight");
            if (sight != null)
            {
                MeshFilter rearSight = sight.GetComponent<MeshFilter>();
                if (sight.name == "Rear_Sight" && rearSight != null
                    && rearSight.sharedMesh != null)
                {
                    Bounds rearBounds = rearSight.sharedMesh.bounds;
                    Vector3 aperture = new Vector3(rearBounds.center.x,
                        rearBounds.max.y - Mathf.Min(0.008f, rearBounds.extents.y * 0.4f),
                        rearBounds.center.z);
                    return model.InverseTransformPoint(sight.TransformPoint(aperture));
                }
                return model.InverseTransformPoint(sight.position);
            }

            // The AK74 sight is part of its main mesh rather than a separate object.
            Bounds bounds = new Bounds();
            bool found = false;
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds meshBounds = filter.sharedMesh.bounds;
                for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 corner = meshBounds.center + Vector3.Scale(meshBounds.extents,
                        new Vector3(x, y, z));
                    Vector3 local = model.InverseTransformPoint(
                        filter.transform.TransformPoint(corner));
                    if (!found) { bounds = new Bounds(local, Vector3.zero); found = true; }
                    else bounds.Encapsulate(local);
                }
            }
            if (!found) return new Vector3(0f, 0.1f, 0.1f);
            float rearZ = reversed ? bounds.max.z - 0.06f : bounds.min.z + 0.06f;
            return new Vector3(bounds.center.x, bounds.max.y - 0.025f, rearZ);
        }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay) return;
            pendingFire = false;
            if (LoadoutWindow.IsOpen || GunWorkbenchWindow.IsOpen) return;
            if (inVehicle || Time.timeScale <= 0f) return;
            bool thirdPerson = viewController != null && viewController.IsThirdPerson;
            bool armed = HasEquippedWeapon;
            if (firstPersonModel != null) firstPersonModel.SetActive(armed && !thirdPerson);
            if (thirdPersonModel != null) thirdPersonModel.SetActive(armed && thirdPerson);

            recoil = Mathf.MoveTowards(recoil, 0f,
                Time.deltaTime * (IsPistol ? 0.45f : 0.85f));

            if (reloadEndTime >= 0f && Time.time >= reloadEndTime)
            {
                int needed = magazineSize - ammunition;
                ammunition += inventory != null && loadout != null && loadout.Length > 0
                    ? inventory.Take(loadout[activeSlot].reserveAmmo, needed) : needed;
                reloadEndTime = -1f;
                GameplayFeedback.Sound("Ready" + WeaponSoundSuffix, transform.position, true);
            }

            Keyboard keyboard = Keyboard.current;
            nearbyWeapon = null;
            if (viewController == null || !viewController.BuildingMode)
            {
                float nearest = 9f;
                foreach (WeaponPickup pickup in WeaponPickup.Active)
                {
                    if (pickup == null) continue;
                    float distance = (pickup.transform.position - transform.position).sqrMagnitude;
                    if (distance >= nearest) continue;
                    nearest = distance;
                    nearbyWeapon = pickup;
                }
                if (nearbyWeapon != null && keyboard != null && keyboard.eKey.wasPressedThisFrame)
                {
                    if (CollectWeapon(nearbyWeapon)) nearbyWeapon = null;
                }
            }
            if (keyboard != null && loadout != null && loadout.Length > 0)
            {
                if (keyboard.digit1Key.wasPressedThisFrame) SelectEquipped(0);
                else if (keyboard.digit2Key.wasPressedThisFrame) SelectEquipped(1);
                else if (keyboard.digit3Key.wasPressedThisFrame) SelectEquipped(2);
            }
            if (armed && keyboard != null && keyboard.rKey.wasPressedThisFrame && ammunition < magazineSize
                && (viewController == null || !viewController.BuildingMode))
                BeginReload();

            Mouse mouse = Mouse.current;
            if (armed && Cursor.lockState == CursorLockMode.Locked && mouse != null
                && (viewController == null || !viewController.BuildingMode)
                && !CyberHud.WheelOpen
                && (mouse.leftButton.isPressed || mouse.leftButton.wasPressedThisFrame)
                && Time.time >= nextShotTime && Time.time >= equipUntil && reloadEndTime < 0f)
            {
                if (ammunition > 0)
                {
                    pendingFire = true;
                    pendingThirdPersonFire = thirdPerson;
                }
                else
                {
                    BeginReload();
                    if (reloadEndTime < 0f && Time.time >= dryFireAt)
                    {
                        GameplayFeedback.Sound("DryFire", transform.position, true);
                        dryFireAt = Time.time + .35f;
                    }
                }
            }
        }

        private bool CollectWeapon(WeaponPickup pickup)
        {
            if (loadout == null || ownedSlots == null) return false;
            for (int i = 0; i < loadout.Length; i++)
            {
                if (loadout[i] == null || loadout[i].displayName != pickup.WeaponName)
                    continue;
                if (ownedSlots[i])
                {
                    if (inventory == null || inventory.Add(PrototypeInventory.ItemType.Scrap, 1) == 0)
                        return false;
                    if (pickup.ReserveRounds > 0)
                        inventory.Add(pickup.Ammunition, pickup.ReserveRounds);
                    ShowStatus("Salvaged " + pickup.WeaponName);
                    pickup.Collect();
                    return true;
                }
                ownedSlots[i] = true;
                if (inventory != null && pickup.ReserveRounds > 0)
                    inventory.Add(pickup.Ammunition, pickup.ReserveRounds);
                OnAcquired(i, "Picked up");
                pickup.Collect();
                return true;
            }
            return false;
        }

        public bool OwnsWeapon(string weaponName)
        {
            if (loadout == null || ownedSlots == null) return false;
            for (int i = 0; i < loadout.Length; i++)
                if (loadout[i] != null && loadout[i].displayName == weaponName)
                    return ownedSlots[i];
            return false;
        }

        // Gives a loadout weapon with a full magazine (used by the quest giver). False if already owned.
        public bool GrantWeapon(string weaponName)
        {
            if (loadout == null || ownedSlots == null) return false;
            for (int i = 0; i < loadout.Length; i++)
            {
                if (loadout[i] == null || loadout[i].displayName != weaponName) continue;
                if (ownedSlots[i]) return false;
                ownedSlots[i] = true;
                int full = SlotMagazine(i);
                if (slotAmmunition != null && i < slotAmmunition.Length) slotAmmunition[i] = full;
                if (activeSlot == i) ammunition = full; // SelectSlot stores the current count first
                OnAcquired(i, "Received");
                return true;
            }
            return false;
        }

        public bool TryReceiveLootedWeapon(string weaponName, int loadedRounds)
        {
            if (loadout == null || ownedSlots == null) return false;
            for (int i = 0; i < loadout.Length; i++)
            {
                if (loadout[i] == null || loadout[i].displayName != weaponName) continue;
                if (ownedSlots[i])
                {
                    PrototypeInventory.ItemType item = weaponName == "M4"
                        ? PrototypeInventory.ItemType.M4 : PrototypeInventory.ItemType.Pistol;
                    return inventory != null && inventory.Add(item, 1) == 1;
                }
                ownedSlots[i] = true;
                OnAcquired(i, "Taken");
                if (activeSlot == i && HasEquippedWeapon)
                {
                    ammunition = Mathf.Clamp(loadedRounds, 0, magazineSize);
                    slotAmmunition[i] = ammunition;
                }
                else if (slotAmmunition != null && i < slotAmmunition.Length)
                    slotAmmunition[i] = Mathf.Clamp(loadedRounds, 0, SlotMagazine(i));
                return true;
            }
            return false;
        }

        private void ShowStatus(string message)
        {
            statusMessage = message;
            statusUntil = Time.unscaledTime + 2.5f;
        }

        private void LateUpdate()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (inVehicle || LoadoutWindow.IsOpen || GunWorkbenchWindow.IsOpen) return;
            bool aiming = viewController != null && viewController.IsAiming;
            bool quickThirdPersonAim = viewController != null && viewController.IsThirdPerson
                && Mouse.current != null
                && (Mouse.current.leftButton.isPressed || Mouse.current.leftButton.wasPressedThisFrame)
                && Cursor.lockState == CursorLockMode.Locked;
            aimBlend = quickThirdPersonAim ? 1f : Mathf.MoveTowards(aimBlend,
                aiming ? 1f : 0f, aimPoseSpeed * Time.deltaTime);

            if (firstPersonModel != null)
            {
                Transform gun = firstPersonModel.transform;
                Vector3 lowered = firstPersonRestPosition + new Vector3(0.02f, -0.05f, -0.03f);
                gun.localPosition = Vector3.Lerp(lowered, firstPersonAimPosition,
                        Mathf.SmoothStep(0f, 1f, aimBlend))
                    - Vector3.forward * recoil;
                float aimPose = Mathf.SmoothStep(0f, 1f, aimBlend);
                Quaternion baseRotation = Quaternion.Slerp(firstPersonRestRotation, firstPersonAimRotation, aimPose);
                gun.localRotation = baseRotation;
                float reloadPose = reloadEndTime >= 0f
                    ? Mathf.Sin(Mathf.Clamp01((Time.time - reloadStartTime) / reloadSeconds) * Mathf.PI) : 0f;
                float drawPose = Mathf.Clamp01((equipUntil - Time.time) / .3f);
                float lower = Mathf.Max(reloadPose, drawPose);
                float motion = 0f;
                CharacterController motor = GetComponent<CharacterController>();
                if (motor != null && motor.isGrounded)
                    motion = Mathf.Clamp01(new Vector2(motor.velocity.x, motor.velocity.z).magnitude / 5f);
                float bob = Mathf.Sin(Time.time * 11f) * .008f * motion * (1f - aimBlend);
                gun.localPosition += new Vector3(.035f * reloadPose, bob - .16f * lower, -.08f * lower);
                gun.localRotation = Quaternion.Euler(
                        (IsPistol ? -recoil * 100f : 0f) + 22f * lower,
                        0f, -18f * reloadPose)
                    * baseRotation;
            }

            if (thirdPersonModel != null)
            {
                Transform gun = thirdPersonModel.transform;
                Vector3 lowered = thirdPersonRestPosition + new Vector3(0f, -0.25f, -0.13f);
                Vector3 aimed = thirdPersonRestPosition + new Vector3(0f, 0.04f, 0.08f);
                Quaternion aimRotation = viewController != null
                    ? Quaternion.Inverse(gun.parent.rotation) * viewController.ViewRotation
                        * thirdPersonRestRotation
                    : thirdPersonRestRotation;
                gun.localPosition = Vector3.Lerp(lowered, aimed, aimBlend)
                    - Vector3.forward * recoil;
                gun.localRotation = Quaternion.Slerp(
                    thirdPersonRestRotation * Quaternion.Euler(50f, -6f, 0f),
                    aimRotation, aimBlend);
            }

            if (pendingFire)
            {
                Fire(pendingThirdPersonFire);
                pendingFire = false;
            }
        }

        private void BeginReload()
        {
            if (reloadEndTime < 0f && (inventory == null || loadout == null
                || loadout.Length == 0 || inventory.Count(loadout[activeSlot].reserveAmmo) > 0))
            {
                reloadStartTime = Time.time;
                reloadEndTime = Time.time + reloadSeconds;
                GameplayFeedback.Sound("Reload" + WeaponSoundSuffix, transform.position, true);
            }
        }

        private void Fire(bool thirdPerson)
        {
            if (aimCamera == null) return;

            ammunition--;
            nextShotTime = Time.time + 1f / roundsPerSecond;
            recoil = IsPistol ? 0.06f : 0.13f;

            Ray ray = aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            Vector3 end = ray.GetPoint(range);
            if (Physics.Raycast(ray, out RaycastHit hit, range, ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                end = hit.point;
                PrototypeTarget target = hit.collider.GetComponentInParent<PrototypeTarget>();
                if (target != null) target.ApplyDamage(damage);
                HostileNpc hostile = hit.collider.GetComponentInParent<HostileNpc>();
                if (hostile != null) hostile.ApplyDamage(damage);
                GameplayFeedback.Hit(hit, hostile != null);
            }

            Transform muzzle = thirdPerson ? thirdPersonMuzzle : firstPersonMuzzle;
            GameplayFeedback.Shot(IsPistol, muzzle != null ? muzzle.position : ray.origin,
                ray.direction, muzzle, true);
            DrawTracer(muzzle != null ? muzzle.position : ray.origin, end);
        }

        private static void DrawTracer(Vector3 start, Vector3 end)
        {
            if (tracerMaterial == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                tracerMaterial = new Material(shader);
                tracerMaterial.color = new Color(1f, 0.85f, 0.25f);
            }

            GameObject tracer = new GameObject("Shot Tracer");
            LineRenderer line = tracer.AddComponent<LineRenderer>();
            line.sharedMaterial = tracerMaterial;
            line.positionCount = 2;
            line.SetPosition(0, start);
            line.SetPosition(1, end);
            line.startWidth = 0.025f;
            line.endWidth = 0.006f;
            line.useWorldSpace = true;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            Object.Destroy(tracer, 0.08f);
        }

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (inVehicle) return;
            if (nearbyWeapon != null)
                GUI.Box(new Rect(Screen.width * .5f - 145f, Screen.height - 118f,
                    290f, 32f), "E: Pick up " + nearbyWeapon.WeaponName);
            if (Time.unscaledTime < statusUntil)
                GUI.Box(new Rect(Screen.width * .5f - 145f, Screen.height - 158f,
                    290f, 32f), statusMessage);
            if (CyberHud.IsActive) return; // the cyber HUD draws the ammo bar instead
            if (!HasEquippedWeapon)
            {
                GUI.Box(new Rect(Screen.width - 256f, Screen.height - 72f, 244f, 60f), "Unarmed\nNo weapon yet");
                return;
            }
            string weaponName = loadout != null && activeSlot < loadout.Length && loadout[activeSlot] != null
                ? loadout[activeSlot].displayName : "Gun";
            int reserve = inventory != null && loadout != null && loadout.Length > 0
                ? inventory.Count(loadout[activeSlot].reserveAmmo) : -1;
            string reserveText = reserve >= 0 ? " + " + reserve : "";
            string ammoText = reloadEndTime >= 0f
                ? $"{weaponName}  Reloading...\n{ammunition} / {magazineSize}{reserveText}"
                : $"{weaponName}  {ammunition} / {magazineSize}{reserveText}\n1/2/3: Weapon  L: Loadout  R: Reload";
            GUI.Box(new Rect(Screen.width - 256f, Screen.height - 72f, 244f, 60f), ammoText);
        }

        private void SelectSlot(int index)
        {
            if (loadout == null || index < 0 || index >= loadout.Length || loadout[index] == null)
                return;
            if (ownedSlots != null && !ownedSlots[index])
            {
                ShowStatus("Find " + loadout[index].displayName + " in the world");
                return;
            }
            if (slotAmmunition == null || slotAmmunition.Length != loadout.Length)
            {
                slotAmmunition = new int[loadout.Length];
                for (int i = 0; i < loadout.Length; i++)
                    slotAmmunition[i] = loadout[i] != null ? SlotMagazine(i) : 0;
            }
            else if (activeSlot >= 0 && activeSlot < slotAmmunition.Length)
                slotAmmunition[activeSlot] = ammunition;

            SetAllModelsInactive();
            activeSlot = index;
            holstered = false;
            equipUntil = Time.time + .3f;
            WeaponSlot slot = loadout[index];
            firstPersonModel = slot.firstPersonModel;
            thirdPersonModel = slot.thirdPersonModel;
            firstPersonMuzzle = slot.firstPersonMuzzle;
            thirdPersonMuzzle = slot.thirdPersonMuzzle;
            if (viewController != null)
                viewController.SetAimFieldOfView(slot.precisionFieldOfView > 0f
                    ? slot.precisionFieldOfView : 50f);
            roundsPerSecond = Mathf.Max(.1f, slot.roundsPerSecond);
            magazineSize = SlotMagazine(index);
            reloadSeconds = Mathf.Max(.1f, SlotReloadSeconds(index));
            damage = Mathf.Max(1f, SlotDamage(index));
            ammunition = Mathf.Clamp(slotAmmunition[index], 0, magazineSize);
            reloadEndTime = -1f;
            nextShotTime = 0f;
            recoil = 0f;
            CacheRestPositions();
            SetupSoldierIK();
            if (Time.timeSinceLevelLoad > .1f)
                GameplayFeedback.Sound("Equip" + WeaponSoundSuffix, transform.position, true);
        }

        private void SetAllModelsInactive()
        {
            if (loadout != null && loadout.Length > 0)
            {
                foreach (WeaponSlot slot in loadout)
                {
                    if (slot == null) continue;
                    if (slot.firstPersonModel != null) slot.firstPersonModel.SetActive(false);
                    if (slot.thirdPersonModel != null) slot.thirdPersonModel.SetActive(false);
                }
            }
            else
            {
                if (firstPersonModel != null) firstPersonModel.SetActive(false);
                if (thirdPersonModel != null) thirdPersonModel.SetActive(false);
            }
        }
    }
}
