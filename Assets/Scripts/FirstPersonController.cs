using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class FirstPersonController : MonoBehaviour
    {
        [SerializeField] private Transform cameraPivot;
        [SerializeField] private Camera playerCamera;
        [SerializeField] private GameObject characterVisual;
        [SerializeField, Min(0.1f)] private float walkSpeed = 5f;
        [SerializeField, Min(0.1f)] private float sprintSpeed = 8f;
        [SerializeField, Min(0.1f)] private float jumpHeight = 1.2f;
        [SerializeField, Min(0.01f)] private float mouseSensitivity = 0.12f;
        [SerializeField] private float gravity = -22f;
        [SerializeField, Range(30f, 80f)] private float aimFieldOfView = 50f;

        private CharacterController characterController;
        private Animator characterAnimator;
        private bool hasLocomotionParameters;
        private bool checkedLocomotionParameters;
        private Vector3 spawnPosition;
        private float verticalSpeed;
        private float pitch;
        private float yaw;
        private float normalFieldOfView;
        private bool inVehicle;
        private Font controlsFont;
        private GUIStyle controlsBoxStyle;
        private GUIStyle controlsLabelStyle;

        public bool BuildingMode { get; set; }
        public bool IsInVehicle => inVehicle;
        public bool IsThirdPerson => false;
        public bool IsPrecisionAiming => !BuildingMode && Cursor.lockState == CursorLockMode.Locked
            && Mouse.current != null && Mouse.current.rightButton.isPressed;
        public bool IsAiming => IsPrecisionAiming;
        public Quaternion ViewRotation => Quaternion.Euler(pitch, yaw, 0f);

        public void RestorePose(Vector3 position, Quaternion rotation)
        {
            RespawnAt(position);
            yaw = rotation.eulerAngles.y;
            pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, rotation.eulerAngles.x), -85f, 85f);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            if (cameraPivot != null) cameraPivot.rotation = ViewRotation;
            if (playerCamera != null && cameraPivot != null)
                playerCamera.transform.SetPositionAndRotation(cameraPivot.position, ViewRotation);
        }

        public void SetAimFieldOfView(float fieldOfView)
        {
            aimFieldOfView = Mathf.Clamp(fieldOfView, 15f, 80f);
        }

        public void RespawnAt(Vector3 position)
        {
            if (characterController == null) characterController = GetComponent<CharacterController>();
            bool wasEnabled = characterController != null && characterController.enabled;
            if (characterController != null) characterController.enabled = false;
            transform.position = position;
            if (characterController != null) characterController.enabled = wasEnabled;
            verticalSpeed = 0f;
            spawnPosition = position;
        }

        public void SetVehicleMode(bool active)
        {
            inVehicle = active;
            if (active && characterVisual != null)
                characterVisual.SetActive(false);
        }

        public void ResumeCameraFromCurrentPosition()
        {
            if (playerCamera == null) return;
            Vector3 viewAngles = playerCamera.transform.eulerAngles;
            yaw = viewAngles.y;
            pitch = Mathf.DeltaAngle(0f, viewAngles.x);
        }

        public void ConfigureView(Transform pivot, Camera camera, GameObject visual)
        {
            cameraPivot = pivot;
            playerCamera = camera;
            characterVisual = visual;
            characterAnimator = visual != null ? visual.GetComponentInChildren<Animator>(true) : null;
            checkedLocomotionParameters = false;
            hasLocomotionParameters = false;
        }

        private void Awake()
        {
            if (GetComponent<PlayerFootstepFeedback>() == null)
                gameObject.AddComponent<PlayerFootstepFeedback>();
            characterController = GetComponent<CharacterController>();
            if (playerCamera != null)
                normalFieldOfView = playerCamera.fieldOfView;
            spawnPosition = transform.position;
            yaw = transform.eulerAngles.y;
            characterAnimator = characterVisual != null
                ? characterVisual.GetComponentInChildren<Animator>(true) : null;
            checkedLocomotionParameters = false;
            hasLocomotionParameters = false;
            if (characterVisual != null)
                characterVisual.SetActive(false);
        }

        private void OnDisable()
        {
            // Cursor state is owned by CursorControl (it re-locks/hides every frame).
        }

        private void OnDestroy()
        {
            if (controlsFont != null) Destroy(controlsFont);
        }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay) return;
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (keyboard == null)
                return;

            // Esc no longer releases the cursor: it opens the pause menu (GameMenu) and
            // CursorControl keeps the pointer hidden and locked during play.

            if (Cursor.lockState == CursorLockMode.Locked && mouse != null && cameraPivot != null
                && !CyberHud.WheelOpen) // the Tab weapon wheel uses the mouse instead
            {
                Vector2 mouseDelta = mouse.delta.ReadValue() * mouseSensitivity * GameMenu.LookSensitivity;
                yaw += mouseDelta.x;
                pitch = Mathf.Clamp(pitch - mouseDelta.y, -85f, 85f);
            }

            Vector2 input = Vector2.zero;
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) input.y += 1f;
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) input.y -= 1f;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) input.x += 1f;
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) input.x -= 1f;
            input = Vector2.ClampMagnitude(input, 1f);

            bool grounded = characterController.isGrounded;
            if (grounded && verticalSpeed < 0f)
                verticalSpeed = -2f;
            if (grounded && keyboard.spaceKey.wasPressedThisFrame)
                verticalSpeed = Mathf.Sqrt(jumpHeight * -2f * gravity);
            verticalSpeed += gravity * Time.deltaTime;

            bool sprinting = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            float speed = sprinting ? sprintSpeed : walkSpeed;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Vector3 horizontal = transform.right * input.x + transform.forward * input.y;
            characterController.Move((horizontal * speed + Vector3.up * verticalSpeed) * Time.deltaTime);
            if (!checkedLocomotionParameters && characterAnimator != null && characterAnimator.isInitialized)
            {
                bool hasSpeed = false, hasGrounded = false;
                foreach (AnimatorControllerParameter parameter in characterAnimator.parameters)
                {
                    if (parameter.name == "MoveSpeed") hasSpeed = true;
                    if (parameter.name == "Grounded") hasGrounded = true;
                }
                hasLocomotionParameters = hasSpeed && hasGrounded;
                checkedLocomotionParameters = true;
            }
            if (characterAnimator != null && characterAnimator.isActiveAndEnabled
                && hasLocomotionParameters)
            {
                float animationSpeed = input.magnitude * (sprinting ? 1f : 0.5f);
                characterAnimator.SetFloat("MoveSpeed", animationSpeed, 0.12f, Time.deltaTime);
                characterAnimator.SetBool("Grounded", characterController.isGrounded && verticalSpeed <= 0f);
            }

            if (transform.position.y < -10f)
            {
                characterController.enabled = false;
                transform.position = spawnPosition;
                characterController.enabled = true;
                verticalSpeed = 0f;
            }
        }

        private void LateUpdate()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (cameraPivot == null || playerCamera == null)
                return;

            cameraPivot.rotation = Quaternion.Euler(pitch, yaw, 0f);
            playerCamera.transform.position = cameraPivot.position;
            playerCamera.transform.rotation = cameraPivot.rotation;
            float desiredFieldOfView = IsPrecisionAiming ? aimFieldOfView : normalFieldOfView;
            playerCamera.fieldOfView = Mathf.Lerp(playerCamera.fieldOfView,
                desiredFieldOfView, 1f - Mathf.Exp(-10f * Time.deltaTime));
            if (characterVisual != null && !inVehicle)
                characterVisual.SetActive(false);
        }

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay || HoundGarageStation.AnyOpen) return;
            if (BuildingMode) return;
            if (controlsLabelStyle == null)
            {
                controlsFont = Font.CreateDynamicFontFromOSFont(
                    new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Segoe UI", "Arial" }, 16);
                controlsBoxStyle = new GUIStyle(GUI.skin.box) { font = controlsFont };
                controlsLabelStyle = new GUIStyle(GUI.skin.label) { font = controlsFont };
            }
            float top = CyberHud.TopLeftReserved; // keep clear of the cyber HUD radar frame
            GUI.Box(new Rect(12f, 12f + top, 500f, 128f),
                GameLanguage.T("조작법", "Prototype controls"), controlsBoxStyle);
            GUI.Label(new Rect(24f, 35f + top, 470f, 22f),
                GameLanguage.T("WASD: 이동   Shift: 달리기   Space: 점프",
                    "WASD: Move   Shift: Sprint   Space: Jump"), controlsLabelStyle);
            GUI.Label(new Rect(24f, 58f + top, 470f, 22f),
                GameLanguage.T("마우스: 시점 조작   Esc: 메뉴",
                    "Mouse: Look   Esc: Menu"), controlsLabelStyle);
            GUI.Label(new Rect(24f, 81f + top, 470f, 22f),
                GameLanguage.T("1인칭 시점   F: 차량 탑승 / 내리기",
                    "First-person   F: Enter / exit vehicle"), controlsLabelStyle);
            GUI.Label(new Rect(24f, 104f + top, 470f, 22f),
                GameLanguage.T("좌클릭: 발사   우클릭 유지: 정밀 조준   Tab: 무기",
                    "LMB: Fire   Hold RMB: Precision aim   Tab: Weapons"), controlsLabelStyle);

            if (Cursor.lockState == CursorLockMode.Locked
                && !(IsPrecisionAiming && !IsThirdPerson))
                GUI.Label(new Rect(Screen.width / 2f - 4f, Screen.height / 2f - 10f, 20f, 20f), "+");
        }
    }
}
