using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using AlphaProject;
using UnityEngine;
using Object = UnityEngine.Object;

public static class VerifyFourSpeedTransmission
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly StringBuilder Report = new StringBuilder();
    private static void Check(bool condition, string message)
    {
        Report.AppendLine((condition ? "PASS " : "FAIL ") + message);
        if (!condition) throw new Exception(message);
    }
    private static void Tick(FourSpeedTransmission box, float speed, int frames = 60, bool reverse = false)
    {
        for (int i = 0; i < frames; i++) box.Step(speed, 24f, 9f, reverse, true, .02f);
    }
    private static void Set(object target, string field, object value) => target.GetType().GetField(field, Private).SetValue(target, value);
    private static void Call(object target, string method) => target.GetType().GetMethod(method, Private).Invoke(target, null);

    public static string Main()
    {
        Report.Clear();
        GameObject root = null;
        try
        {
            Check(Application.isPlaying, "Play mode active");
            var box = new FourSpeedTransmission();
            Check(box.Gear == 1 && box.EngineRpm == 800f, "Starts in first gear at idle");
            Tick(box, 6.6f);
            float firstRpm = box.EngineRpm;
            float firstTorque = box.TorqueMultiplier;
            Tick(box, 6.8f, 1);
            Check(box.Gear == 2 && box.IsShifting, "First upshift at approximately 24 km/h");
            Check(box.TorqueMultiplier < firstTorque * .3f, "Clutch reduces torque during shift");
            Tick(box, 6.8f, 12);
            Check(!box.IsShifting && box.EngineRpm < firstRpm - 1000f, "Shift settles with lower RPM");
            for (int i = 0; i < 200; i++) Tick(box, i % 2 == 0 ? 6.6f : 6.8f, 1);
            Check(box.Gear == 2, "Boundary oscillation does not hunt between gears");
            Tick(box, 12.1f);
            Check(box.Gear == 3, "Upshifts to third at approximately 43 km/h");
            Tick(box, 18.1f);
            Check(box.Gear == 4, "Upshifts to fourth at approximately 65 km/h");
            Tick(box, 40f);
            Check(box.Gear == 4 && box.EngineRpm <= 6000f, "No fifth gear and RPM bounded at overspeed");
            Tick(box, 12f);
            Check(box.Gear == 3, "Deceleration downshifts fourth to third");
            Tick(box, 8f);
            Check(box.Gear == 2, "Deceleration downshifts third to second");
            Tick(box, 4f);
            Check(box.Gear == 1, "Deceleration downshifts second to first");
            Tick(box, -5f, 60, true);
            Check(box.Gear == -1 && Mathf.Approximately(box.TorqueMultiplier, .7f), "Reverse remains a separate gear");
            Tick(box, 0f);
            Check(box.Gear == 1, "Forward restart returns to first");
            box.Step(18f, 24f, 9f, false, true, 0f);
            Check(box.Gear == 1, "Paused gearbox does not advance");
            var scaled = new FourSpeedTransmission();
            for (int i = 0; i < 60; i++) scaled.Step(14f, 48f, 9f, false, true, .02f);
            Check(scaled.Gear == 2, "Shift speeds track configured maximum speed");

            root = new GameObject("Temporary transmission verification");
            root.transform.position = new Vector3(0f, 10000f, 0f);
            var body = root.AddComponent<Rigidbody>();
            body.useGravity = false;
            var car = root.AddComponent<HoundV2Controller>();
            car.enabled = false;
            var wheels = new HoundV2Controller.Wheel[4];
            for (int i = 0; i < 4; i++)
            {
                var wheelObject = new GameObject("Wheel " + i);
                wheelObject.transform.SetParent(root.transform, false);
                wheels[i].collider = wheelObject.AddComponent<WheelCollider>();
            }
            car.Configure(wheels[0], wheels[1], wheels[2], wheels[3], null, null, null, null, null, null, null, null, null);
            Set(car, "forwardPressed", true);
            body.linearVelocity = Vector3.zero;
            Call(car, "FixedUpdate");
            float launchTorque = wheels[2].collider.motorTorque;
            Check(launchTorque > 1500f && wheels[0].collider.motorTorque == 0f, "First gear applies launch torque to rear wheels only");
            foreach (float speed in new[] { 8f, 13f, 19f })
            {
                body.linearVelocity = Vector3.forward * speed;
                for (int i = 0; i < 60; i++) Call(car, "FixedUpdate");
            }
            Check(car.CurrentGear == 4 && wheels[2].collider.motorTorque > 0f
                && wheels[2].collider.motorTorque < launchTorque, "Fourth gear actually changes wheel torque");
            body.linearVelocity = Vector3.forward * 25f;
            Call(car, "FixedUpdate");
            Check(wheels[2].collider.motorTorque == 0f, "Existing forward speed cap preserved");
            Set(car, "forwardPressed", false);
            Set(car, "brakeReversePressed", true);
            body.linearVelocity = Vector3.forward * 10f;
            Call(car, "FixedUpdate");
            Check(wheels[2].collider.motorTorque == 0f && wheels[2].collider.brakeTorque > 0f,
                "Reverse input brakes before changing direction");
            body.linearVelocity = Vector3.zero;
            for (int i = 0; i < 60; i++) Call(car, "FixedUpdate");
            Check(car.CurrentGear == -1 && wheels[2].collider.motorTorque < 0f, "Reverse drives rear wheels backward");
            Set(car, "handbrakePressed", true);
            Call(car, "FixedUpdate");
            Check(wheels[2].collider.motorTorque == 0f && wheels[2].collider.brakeTorque > 0f, "Handbrake still overrides engine torque");

            Check(Mathf.Approximately(car.SoundVolume, .45f), "Vehicle sound multiplier reduced to 45 percent");
            var audio = car.GetComponent<VehicleAudioFeedback>();
            audio.enabled = false;
            Call(audio, "Start");
            for (int i = 0; i < 60; i++) Call(audio, "Update");
            var sources = root.GetComponents<AudioSource>();
            Check(sources.Count(s => s.loop && s.isPlaying) == 2, "Existing imported engine loops still play");
            Check(sources.All(s => s.volume <= .4f * GameplayFeedback.Library.masterVolume * .45f + .001f),
                "Engine loop levels respect reduced vehicle volume");
            car.InputEnabled = false;
            for (int i = 0; i < 120; i++) Call(audio, "Update");
            Check(sources.All(s => !s.isPlaying), "Engine loops fade out when unoccupied");
            Report.AppendLine("COMPLETE");
        }
        finally
        {
            if (root != null) Object.Destroy(root);
            File.WriteAllText("Verification/FourSpeedTransmissionTest.txt", Report.ToString());
        }
        return Report.ToString();
    }
}
