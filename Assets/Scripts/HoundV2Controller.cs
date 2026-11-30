using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AlphaProject
{
    [RequireComponent(typeof(Rigidbody))]
    public sealed class HoundV2Controller : MonoBehaviour
    {
        [Serializable]
        public struct Wheel
        {
            public WheelCollider collider;
            public Transform visualPivot;
        }

        [Header("Wheels")]
        [SerializeField] private Wheel frontLeft;
        [SerializeField] private Wheel frontRight;
        [SerializeField] private Wheel backLeft;
        [SerializeField] private Wheel backRight;

        [Header("Lights")]
        [SerializeField] private Renderer backLeftLight;
        [SerializeField] private Renderer backCenterLight;
        [SerializeField] private Renderer backRightLight;
        [SerializeField] private Renderer frontLeftBulb;
        [SerializeField] private Renderer frontRightBulb;
        [SerializeField] private Renderer frontLeftLens;
        [SerializeField] private Renderer frontRightLens;
        [SerializeField] private Light frontLeftBeam;
        [SerializeField] private Light frontRightBeam;

        [Header("Driving")]
        [SerializeField, Min(0f)] private float motorTorque = 1500f;
        [SerializeField, Min(0f)] private float brakeTorque = 4500f;
        [SerializeField, Min(0f)] private float rearHandbrakeTorque = 8000f;
        [SerializeField, Range(0f, 1f)] private float rearHandbrakeSidewaysGrip = 0.3f;
        [SerializeField, Min(0f)] private float maximumForwardSpeed = 24f;
        [SerializeField, Min(0f)] private float maximumReverseSpeed = 9f;
        [SerializeField, Range(0f, 50f)] private float maximumSteerAngle = 30f;
        [SerializeField, Range(0.1f, 1f)] private float highSpeedSteerFactor = 0.35f;
        [SerializeField, Min(0f)] private float steeringSpeed = 120f;
        [SerializeField, Min(0.01f)] private float directionChangeSpeed = 0.35f;
        [SerializeField] private bool standardSteering;

        [Header("Engine upgrades (garage, tiers 1-3)")]
        // Tier 3 = about 2x the stock top speed, as requested. Torque rises too so the car can reach it.
        [SerializeField] private float[] engineTopSpeedMultipliers = { 1.3f, 1.65f, 2f };
        [SerializeField] private float[] engineTorqueMultipliers = { 1.3f, 1.7f, 2.2f };

        [Header("Audio")]
        [SerializeField, Range(0f, 1f)] private float vehicleSoundVolume = .45f;

        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static readonly Color RearGlow = new Color(6f, 0.015f, 0.015f, 1f);
        private static readonly Color FrontGlow = new Color(6f, 6f, 5f, 1f);

        private Rigidbody body;
        private MaterialPropertyBlock propertyBlock;
        private WheelFrictionCurve normalBackLeftSidewaysFriction;
        private WheelFrictionCurve normalBackRightSidewaysFriction;
        private bool forwardPressed;
        private bool brakeReversePressed;
        private bool handbrakePressed;
        private bool steerRightPressed;
        private bool steerLeftPressed;
        private bool headlightsOn;
        private bool braking;
        private bool reversing;
        private bool rearGripReduced;
        private float currentSteerAngle;
        private readonly FourSpeedTransmission transmission = new FourSpeedTransmission();
        private HoundV2DriverSeat driverSeat;
        private int engineLevel;
        private Font dashboardFont;
        private GUIStyle dashboardStyle;

        public bool InputEnabled { get; set; } = true;

        // Scripted driving (New Game opening). Overrides the keyboard while active.
        private bool autopilot;
        private float autoThrottle;
        private float autoSteer;
        private bool autoBrake;
        public bool AutopilotActive => autopilot;

        public void SetAutopilot(bool active)
        {
            autopilot = active;
            autoThrottle = 0f;
            autoSteer = 0f;
            autoBrake = active;
        }

        // throttle 0..1, steer -1 (left) .. 1 (right), brake = both brakes on.
        public void DriveAutopilot(float throttle, float steer, bool brake)
        {
            autoThrottle = Mathf.Clamp01(throttle);
            autoSteer = Mathf.Clamp(steer, -1f, 1f);
            autoBrake = brake;
        }
        public int CurrentGear => transmission.Gear;
        public float EngineRpm => transmission.EngineRpm;
        public float NormalizedEngineRpm => transmission.NormalizedRpm;
        public bool IsShifting => transmission.IsShifting;
        public float SoundVolume => vehicleSoundVolume;
        public int EngineLevel => engineLevel;
        public float MaximumForwardSpeed => maximumForwardSpeed * EngineMultiplier(engineTopSpeedMultipliers);
        private float MotorTorque => motorTorque * EngineMultiplier(engineTorqueMultipliers);

        public void SetEngineLevel(int level) =>
            engineLevel = Mathf.Clamp(level, 0, HoundV3Customization.MaxEngineLevel);

        private float EngineMultiplier(float[] tiers) =>
            engineLevel <= 0 || tiers == null || tiers.Length == 0 ? 1f
                : Mathf.Max(1f, tiers[Mathf.Min(engineLevel, tiers.Length) - 1]);
        public float SpeedKph => body != null ? body.linearVelocity.magnitude * 3.6f : 0f;
        public bool IsHandbraking => handbrakePressed;
        public bool IsAccelerating => !braking && !handbrakePressed && (forwardPressed || brakeReversePressed);

        public void UseStandardSteering(bool enabled) => standardSteering = enabled;

        public void ConfigureStability(float steerAngle, float highSpeedFactor)
        {
            maximumSteerAngle = Mathf.Clamp(steerAngle, 0f, 50f);
            highSpeedSteerFactor = Mathf.Clamp(highSpeedFactor, 0.1f, 1f);
        }

        public void Configure(
            Wheel frontLeftWheel, Wheel frontRightWheel, Wheel backLeftWheel, Wheel backRightWheel,
            Renderer rearLeft, Renderer rearCenter, Renderer rearRight,
            Renderer headLeft, Renderer headRight, Renderer lensLeft, Renderer lensRight,
            Light beamLeft, Light beamRight)
        {
            frontLeft = frontLeftWheel;
            frontRight = frontRightWheel;
            backLeft = backLeftWheel;
            backRight = backRightWheel;
            backLeftLight = rearLeft;
            backCenterLight = rearCenter;
            backRightLight = rearRight;
            frontLeftBulb = headLeft;
            frontRightBulb = headRight;
            frontLeftLens = lensLeft;
            frontRightLens = lensRight;
            frontLeftBeam = beamLeft;
            frontRightBeam = beamRight;
        }

        private void Awake()
        {
            if (GetComponent<VehicleAudioFeedback>() == null)
                gameObject.AddComponent<VehicleAudioFeedback>();
            if (GetComponent<VehicleWheelEffects>() == null)
                gameObject.AddComponent<VehicleWheelEffects>();
            body = GetComponent<Rigidbody>();
            driverSeat = GetComponent<HoundV2DriverSeat>();
            propertyBlock = new MaterialPropertyBlock();
            if (backLeft.collider != null)
                normalBackLeftSidewaysFriction = backLeft.collider.sidewaysFriction;
            if (backRight.collider != null)
                normalBackRightSidewaysFriction = backRight.collider.sidewaysFriction;
            ApplyLights();
        }

        private void OnDisable()
        {
            if (rearGripReduced) SetRearSidewaysGrip(false);
        }

        private void OnDestroy()
        {
            if (dashboardFont != null) Destroy(dashboardFont);
        }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay) return;
            Keyboard keyboard = Keyboard.current;
            forwardPressed = InputEnabled && keyboard != null && keyboard.wKey.isPressed;
            brakeReversePressed = InputEnabled && keyboard != null && keyboard.sKey.isPressed;
            handbrakePressed = InputEnabled && keyboard != null && keyboard.spaceKey.isPressed;
            steerRightPressed = InputEnabled && keyboard != null
                && (standardSteering ? keyboard.dKey.isPressed : keyboard.aKey.isPressed);
            steerLeftPressed = InputEnabled && keyboard != null
                && (standardSteering ? keyboard.aKey.isPressed : keyboard.dKey.isPressed);

            if (InputEnabled && keyboard != null && keyboard.hKey.wasPressedThisFrame)
                headlightsOn = !headlightsOn;

            if (autopilot)
            {
                // Forward + brake together is how this controller brakes.
                forwardPressed = autoBrake || autoThrottle > .01f;
                brakeReversePressed = autoBrake;
                handbrakePressed = false;
                steerRightPressed = false;
                steerLeftPressed = false;
            }

            ApplyLights();
        }

        private void FixedUpdate()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (body == null)
                return;

            float forwardSpeed = Vector3.Dot(body.linearVelocity, transform.forward);
            float topSpeed = MaximumForwardSpeed;
            float torque = MotorTorque;
            bool changingToForward = forwardPressed && forwardSpeed < -directionChangeSpeed;
            bool changingToReverse = brakeReversePressed && forwardSpeed > directionChangeSpeed;
            braking = (forwardPressed && brakeReversePressed) || changingToForward || changingToReverse;
            reversing = forwardSpeed < -directionChangeSpeed
                || (brakeReversePressed && !braking && forwardSpeed <= directionChangeSpeed);

            transmission.Step(forwardSpeed, topSpeed, maximumReverseSpeed,
                reversing, IsAccelerating, Time.fixedDeltaTime);

            float driveTorque = 0f;
            if (!braking && !handbrakePressed && forwardPressed && forwardSpeed < topSpeed)
                driveTorque = torque * transmission.TorqueMultiplier * (autopilot ? autoThrottle : 1f);
            else if (!braking && !handbrakePressed && brakeReversePressed
                && forwardSpeed > -maximumReverseSpeed)
                driveTorque = -motorTorque * transmission.TorqueMultiplier;  // reverse stays stock

            float rearBrake = handbrakePressed ? rearHandbrakeTorque
                : braking ? brakeTorque : 0f;
            float frontBrake = braking ? brakeTorque : 0f;
            if (rearGripReduced != handbrakePressed)
                SetRearSidewaysGrip(handbrakePressed);
            SetWheelDrive(backLeft.collider, driveTorque, rearBrake);
            SetWheelDrive(backRight.collider, driveTorque, rearBrake);
            SetWheelDrive(frontLeft.collider, 0f, frontBrake);
            SetWheelDrive(frontRight.collider, 0f, frontBrake);

            float steerInput = autopilot ? autoSteer
                : (steerRightPressed ? 1f : 0f) - (steerLeftPressed ? 1f : 0f);
            float speedFactor = Mathf.Lerp(1f, highSpeedSteerFactor,
                Mathf.Clamp01(Mathf.Abs(forwardSpeed) / maximumForwardSpeed));
            currentSteerAngle = Mathf.MoveTowards(currentSteerAngle,
                steerInput * maximumSteerAngle * speedFactor, steeringSpeed * Time.fixedDeltaTime);
            if (frontLeft.collider != null) frontLeft.collider.steerAngle = currentSteerAngle;
            if (frontRight.collider != null) frontRight.collider.steerAngle = currentSteerAngle;
        }

        private void LateUpdate()
        {
            if (GameMenu.IsBlockingGameplay) return;
            UpdateWheelVisual(frontLeft);
            UpdateWheelVisual(frontRight);
            UpdateWheelVisual(backLeft);
            UpdateWheelVisual(backRight);
            ApplyLights();
        }

        private static void SetWheelDrive(WheelCollider wheel, float torque, float brake)
        {
            if (wheel == null) return;
            wheel.motorTorque = torque;
            wheel.brakeTorque = brake;
        }

        private void SetRearSidewaysGrip(bool reduced)
        {
            SetSidewaysGrip(backLeft.collider, normalBackLeftSidewaysFriction, reduced);
            SetSidewaysGrip(backRight.collider, normalBackRightSidewaysFriction, reduced);
            rearGripReduced = reduced;
        }

        private void SetSidewaysGrip(WheelCollider wheel, WheelFrictionCurve normal,
            bool reduced)
        {
            if (wheel == null) return;
            WheelFrictionCurve friction = normal;
            if (reduced) friction.stiffness *= rearHandbrakeSidewaysGrip;
            wheel.sidewaysFriction = friction;
        }

        private static void UpdateWheelVisual(Wheel wheel)
        {
            if (wheel.collider == null || wheel.visualPivot == null) return;
            wheel.collider.GetWorldPose(out Vector3 position, out Quaternion rotation);
            wheel.visualPivot.SetPositionAndRotation(position, rotation);
        }

        private void ApplyLights()
        {
            if (propertyBlock == null) return;

            SetGlow(backLeftLight, braking || reversing, RearGlow);
            SetGlow(backCenterLight, braking, RearGlow);
            SetGlow(backRightLight, braking || reversing, RearGlow);
            SetGlow(frontLeftBulb, headlightsOn, FrontGlow);
            SetGlow(frontRightBulb, headlightsOn, FrontGlow);
            SetGlow(frontLeftLens, headlightsOn, FrontGlow);
            SetGlow(frontRightLens, headlightsOn, FrontGlow);
            if (frontLeftBeam != null) frontLeftBeam.enabled = headlightsOn;
            if (frontRightBeam != null) frontRightBeam.enabled = headlightsOn;
        }

        private void SetGlow(Renderer target, bool enabled, Color glow)
        {
            if (target == null) return;
            target.GetPropertyBlock(propertyBlock);
            propertyBlock.SetColor(EmissionColor, enabled ? glow : Color.black);
            target.SetPropertyBlock(propertyBlock);
        }

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (driverSeat != null ? !driverSeat.IsDriving || driverSeat.InGarage : !InputEnabled) return;
            if (autopilot) return; // no gear box during the opening drive
            if (dashboardStyle == null)
            {
                dashboardFont = Font.CreateDynamicFontFromOSFont(
                    new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Segoe UI", "Arial" }, 16);
                dashboardStyle = new GUIStyle(GUI.skin.box) { font = dashboardFont };
            }
            string gear = CurrentGear < 0 ? "R" : CurrentGear.ToString();
            GUI.Box(new Rect(Screen.width - 228f, Screen.height - 110f, 212f, 66f),
                GameLanguage.T("자동", "AUTO") + "  " + gear
                + (IsShifting ? GameLanguage.T("  변속 중", "  shifting") : "")
                + "\n" + SpeedKph.ToString("0") + " km/h    " + EngineRpm.ToString("0") + " RPM",
                dashboardStyle);
        }
    }
}
