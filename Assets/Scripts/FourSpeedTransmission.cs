using UnityEngine;

namespace AlphaProject
{
    // Speed-based automatic gearbox. Separate thresholds prevent gear hunting on slopes.
    public sealed class FourSpeedTransmission
    {
        private static readonly float[] UpshiftSpeeds = { .28f, .50f, .75f };
        private static readonly float[] GearSpeedLimits = { .33f, .58f, .84f, 1.12f };
        private static readonly float[] TorqueRatios = { 1.4f, 1.05f, .8f, .62f };
        private float shiftRemaining;
        private float shiftCooldown;

        public int Gear { get; private set; } = 1;
        public float EngineRpm { get; private set; } = 800f;
        public bool IsShifting => shiftRemaining > 0f;
        public float NormalizedRpm => Mathf.InverseLerp(800f, 6000f, EngineRpm);
        public float TorqueMultiplier => (Gear < 0 ? .7f : TorqueRatios[Gear - 1])
            * (IsShifting ? .25f : 1f);

        public void Step(float forwardSpeed, float maxForwardSpeed, float maxReverseSpeed,
            bool reverse, bool accelerating, float deltaTime)
        {
            if (deltaTime <= 0f) return;
            shiftRemaining = Mathf.Max(0f, shiftRemaining - deltaTime);
            shiftCooldown = Mathf.Max(0f, shiftCooldown - deltaTime);
            float speed = Mathf.Abs(forwardSpeed);
            float speedFraction = speed / Mathf.Max(1f, maxForwardSpeed);

            if (reverse)
            {
                if (Gear != -1) ShiftTo(-1);
            }
            else if (Gear < 0 || speed < .5f)
            {
                if (Gear != 1) ShiftTo(1);
            }
            else if (shiftCooldown <= 0f)
            {
                if (Gear < 4 && speedFraction >= UpshiftSpeeds[Gear - 1]) ShiftTo(Gear + 1);
                else if (Gear > 1 && speedFraction < UpshiftSpeeds[Gear - 2] * .72f) ShiftTo(Gear - 1);
            }

            float gearLimit = Gear < 0 ? Mathf.Max(1f, maxReverseSpeed)
                : Mathf.Max(1f, maxForwardSpeed) * GearSpeedLimits[Gear - 1];
            float targetRpm = Mathf.Lerp(800f, 6000f, Mathf.Clamp01(speed / gearLimit));
            if (accelerating) targetRpm = Mathf.Max(targetRpm, 1400f);
            EngineRpm = Mathf.MoveTowards(EngineRpm, targetRpm, deltaTime * 10000f);
        }

        private void ShiftTo(int gear)
        {
            Gear = gear;
            shiftRemaining = .18f;
            shiftCooldown = .55f;
        }
    }
}
