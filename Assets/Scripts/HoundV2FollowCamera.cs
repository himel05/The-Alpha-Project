using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    public sealed class HoundV2FollowCamera : MonoBehaviour
    {
        [SerializeField] private Transform target;
        [SerializeField] private Vector3 offset = new Vector3(0f, 3.5f, -7.5f);
        [SerializeField, Min(0f)] private float mouseSensitivity = 0.12f;

        private float orbitYaw;
        private float orbitPitch;
        private float garageDistance;
        private bool initialized;
        private bool garageMode;
        [SerializeField, Min(1f)] private float middleDistance = 11f;
        [SerializeField, Min(1f)] private float farDistance = 15f;
        private int distanceStep;
        private float currentDistance;
        public int DistanceStep => distanceStep;

        public bool GarageMode
        {
            get => garageMode;
            set
            {
                garageMode = value;
                if (value) garageDistance = Mathf.Abs(offset.z);
            }
        }

        public void Configure(Transform followTarget) => target = followTarget;

        public void BeginFollow(Vector3 cameraPosition, Quaternion cameraRotation)
        {
            transform.SetPositionAndRotation(cameraPosition, cameraRotation);
            orbitYaw = target != null ? target.eulerAngles.y : cameraRotation.eulerAngles.y;
            orbitPitch = 0f;
            initialized = true;
            currentDistance = SelectedDistance;
            UpdateCameraPose();
        }

        private void LateUpdate()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (target == null || Time.timeScale <= 0f) return;
            if (!initialized)
            {
                orbitYaw = target.eulerAngles.y;
                initialized = true;
            }

            Keyboard keyboard = Keyboard.current;
            if (!GarageMode && keyboard != null && keyboard.cKey.wasPressedThisFrame)
                distanceStep = (distanceStep + 1) % 3;
            if (GarageMode)
            {
                if (Mouse.current != null)
                {
                    Vector2 pointer = Mouse.current.position.ReadValue();
                    bool orbit = Mouse.current.rightButton.isPressed
                        || (Mouse.current.leftButton.isPressed
                            && !HoundGarageStation.PointerIsOverMenu(pointer));
                    if (orbit)
                    {
                        Vector2 mouseDelta = Mouse.current.delta.ReadValue() * mouseSensitivity * GameMenu.LookSensitivity;
                        orbitYaw += mouseDelta.x;
                        orbitPitch = Mathf.Clamp(orbitPitch - mouseDelta.y, -15f, 60f);
                    }
                    float scroll = Mouse.current.scroll.ReadValue().y;
                    if (Mathf.Abs(scroll) > 0.01f)
                        garageDistance = Mathf.Clamp(garageDistance - Mathf.Sign(scroll) * 0.75f,
                            3.5f, 11f);
                }
                UpdateCameraPose();
                return;
            }
            // Cursor lock/visibility is handled by CursorControl (always hidden while driving).

            if (Cursor.lockState == CursorLockMode.Locked && Mouse.current != null)
            {
                Vector2 mouseDelta = Mouse.current.delta.ReadValue() * mouseSensitivity * GameMenu.LookSensitivity;
                orbitYaw += mouseDelta.x;
                orbitPitch = Mathf.Clamp(orbitPitch - mouseDelta.y, -20f, 30f);
            }

            UpdateCameraPose();
        }

        private float SelectedDistance => distanceStep == 0 ? Mathf.Abs(offset.z)
            : distanceStep == 1 ? Mathf.Max(Mathf.Abs(offset.z), middleDistance)
            : Mathf.Max(middleDistance, farDistance);

        private void UpdateCameraPose()
        {
            if (target == null) return;
            currentDistance = Mathf.Lerp(currentDistance, SelectedDistance,
                1f - Mathf.Exp(-6f * Time.deltaTime));
            Vector3 cameraOffset = GarageMode
                ? new Vector3(offset.x, garageDistance * 0.47f, -garageDistance)
                : new Vector3(offset.x, offset.y + (currentDistance - Mathf.Abs(offset.z)) * .3f, -currentDistance);
            Vector3 pivot = target.position + Vector3.up * 1.1f;
            Vector3 desired = target.position + Quaternion.Euler(orbitPitch, orbitYaw, 0f) * cameraOffset;
            Vector3 direction = desired - pivot;
            float distance = direction.magnitude;
            foreach (RaycastHit hit in Physics.SphereCastAll(pivot, .25f, direction.normalized,
                distance, ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(target)) continue;
                distance = Mathf.Min(distance, Mathf.Max(.4f, hit.distance - .15f));
            }
            transform.position = pivot + direction.normalized * distance;
            Vector3 lookDirection = target.position + Vector3.up * 1.1f - transform.position;
            if (lookDirection.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.LookRotation(lookDirection);
        }

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (!GarageMode) GUI.Label(new Rect(16f, Screen.height - 45f, 360f, 25f),
                "C: Camera distance " + (distanceStep + 1) + "/3   F: Exit vehicle");
        }
    }
}
