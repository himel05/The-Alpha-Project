using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    public sealed class HoundV2DriverSeat : MonoBehaviour
    {
        [SerializeField] private HoundV2Controller vehicle;
        [SerializeField] private FirstPersonController player;
        [SerializeField] private Camera playerCamera;
        [SerializeField] private Camera vehicleCamera;
        [SerializeField, Min(0.5f)] private float enterDistance = 5f;

        private AudioListener playerAudio;
        private AudioListener vehicleAudio;
        private HoundV2FollowCamera vehicleCameraFollow;
        private CharacterController playerCharacter;
        private PrototypeWeapon playerWeapon;
        private bool useSharedCamera;
        private bool driving;
        private bool inGarage;

        public bool IsDriving => driving;
        public bool InGarage => inGarage;
        public void RestoreDriving(bool value)
        {
            if (value && !driving) EnterVehicle();
            else if (!value && driving) ExitVehicle();
        }
        public PrototypeInventory DriverInventory => player != null
            ? player.GetComponent<PrototypeInventory>() : null;

        public void SetGarageMode(bool enabled)
        {
            inGarage = enabled;
            if (vehicle != null) vehicle.InputEnabled = driving && !enabled;
            if (vehicleCameraFollow != null) vehicleCameraFollow.GarageMode = enabled;
            CursorControl.Refresh();
        }

        public void Configure(HoundV2Controller car, FirstPersonController driver,
            Camera driverCamera, Camera carCamera)
        {
            vehicle = car;
            player = driver;
            playerCamera = driverCamera;
            vehicleCamera = carCamera;
        }

        private void Awake()
        {
            if (vehicle == null) vehicle = GetComponent<HoundV2Controller>();
            if (player == null) player = FindFirstObjectByType<FirstPersonController>();
            if (playerCamera == null && player != null)
                playerCamera = player.GetComponentInChildren<Camera>(true);

            useSharedCamera = vehicleCamera == null || vehicleCamera == playerCamera;
            playerCharacter = player != null ? player.GetComponent<CharacterController>() : null;
            playerWeapon = player != null ? player.GetComponent<PrototypeWeapon>() : null;
            playerAudio = playerCamera != null ? playerCamera.GetComponent<AudioListener>() : null;
            if (useSharedCamera && playerCamera != null)
            {
                vehicleCameraFollow = playerCamera.GetComponent<HoundV2FollowCamera>();
                if (vehicleCameraFollow == null)
                    vehicleCameraFollow = playerCamera.gameObject.AddComponent<HoundV2FollowCamera>();
                vehicleCameraFollow.Configure(transform);
            }
            else
            {
                vehicleAudio = vehicleCamera != null ? vehicleCamera.GetComponent<AudioListener>() : null;
                vehicleCameraFollow = vehicleCamera != null
                    ? vehicleCamera.GetComponent<HoundV2FollowCamera>() : null;
                if (vehicleCamera != null) vehicleCamera.enabled = false;
                if (vehicleAudio != null) vehicleAudio.enabled = false;
            }
            if (vehicle != null && player != null) vehicle.InputEnabled = false;
            if (vehicleCameraFollow != null) vehicleCameraFollow.enabled = false;
        }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay || SettlementArrivalIntro.IsPlaying) return;
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.fKey.wasPressedThisFrame || inGarage
                || vehicle == null || player == null || playerCamera == null)
                return;

            if (driving)
            {
                ExitVehicle();
            }
            else if (Vector3.Distance(player.transform.position, transform.position) <= enterDistance)
            {
                EnterVehicle();
            }
        }

        private void EnterVehicle()
        {
            GameplayFeedback.Sound("VehicleEnter", transform.position, false, vehicle != null ? vehicle.SoundVolume : .45f);
            driving = true;
            if (useSharedCamera && vehicleCameraFollow != null)
                vehicleCameraFollow.Configure(transform);
            if (vehicleCameraFollow != null && playerCamera != null)
                vehicleCameraFollow.BeginFollow(playerCamera.transform.position,
                    playerCamera.transform.rotation);
            if (useSharedCamera)
            {
                player.SetVehicleMode(true);
                if (playerWeapon != null) playerWeapon.SetVehicleMode(true);
                player.enabled = false;
                if (playerCharacter != null) playerCharacter.enabled = false;
                if (vehicleCameraFollow != null) vehicleCameraFollow.enabled = true;
                vehicle.InputEnabled = true;
                CursorControl.Refresh();
                return;
            }

            player.enabled = false;
            if (playerCamera != null) playerCamera.enabled = false;
            if (playerAudio != null) playerAudio.enabled = false;
            player.gameObject.SetActive(false);
            if (vehicleCameraFollow != null) vehicleCameraFollow.enabled = true;
            if (vehicleCamera != null) vehicleCamera.enabled = true;
            if (vehicleAudio != null) vehicleAudio.enabled = true;
            vehicle.InputEnabled = true;
            CursorControl.Refresh();
        }

        private void ExitVehicle()
        {
            GameplayFeedback.Sound("VehicleExit", transform.position, false, vehicle != null ? vehicle.SoundVolume : .45f);
            driving = false;
            vehicle.InputEnabled = false;
            if (vehicleCameraFollow != null) vehicleCameraFollow.enabled = false;
            if (!useSharedCamera)
            {
                if (vehicleCamera != null) vehicleCamera.enabled = false;
                if (vehicleAudio != null) vehicleAudio.enabled = false;
            }

            if (playerCharacter != null) playerCharacter.enabled = false;
            Vector3 exitPosition = transform.position - transform.right * 4f + Vector3.up * 2f;
            if (Physics.Raycast(exitPosition, Vector3.down, out RaycastHit hit, 10f))
                exitPosition.y = hit.point.y + 1.2f;
            player.transform.position = exitPosition;
            if (playerCharacter != null) playerCharacter.enabled = true;

            if (useSharedCamera)
            {
                player.SetVehicleMode(false);
                player.ResumeCameraFromCurrentPosition();
                if (playerWeapon != null) playerWeapon.SetVehicleMode(false);
            }
            else
            {
                if (playerCamera != null) playerCamera.enabled = true;
                if (playerAudio != null) playerAudio.enabled = true;
                player.gameObject.SetActive(true);
            }
            player.enabled = true;
            CursorControl.Refresh(); // stays hidden and locked after getting out
        }
    }
}
