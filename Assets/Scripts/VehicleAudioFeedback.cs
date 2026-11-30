using UnityEngine;

namespace AlphaProject
{
    [RequireComponent(typeof(HoundV2Controller))]
    public sealed class VehicleAudioFeedback : MonoBehaviour
    {
        private HoundV2Controller vehicle;
        private HoundV2DriverSeat seat;
        private Rigidbody body;
        private AudioSource idle, drive, electric;
        private bool running, paused;
        private static AudioClip electricClip;

        // Subtle futuristic electric-motor whine mixed over the engine. Generated in code (no asset needed).
        private const float ElectricBaseVolume = .035f;
        private const float ElectricSpeedVolume = .09f;

        private void Start()
        {
            vehicle = GetComponent<HoundV2Controller>();
            seat = GetComponent<HoundV2DriverSeat>();
            body = GetComponent<Rigidbody>();
            idle = Loop("EngineIdle");
            drive = Loop("EngineDrive");
            electric = CreateElectricLayer();
        }

        private AudioSource CreateElectricLayer()
        {
            if (electricClip == null) electricClip = BuildElectricClip();
            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.clip = electricClip;
            source.loop = true;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 4f;
            source.maxDistance = 45f;
            source.volume = 0f;
            source.pitch = .6f;
            return source;
        }

        // One-second seamless loop: every partial has a whole number of cycles per second.
        private static AudioClip BuildElectricClip()
        {
            const int rate = 44100;
            float[] data = new float[rate];
            for (int i = 0; i < rate; i++)
            {
                float t = i / (float)rate;
                float w = 2f * Mathf.PI * t;
                float whine = Mathf.Sin(w * 440f) * .55f
                    + Mathf.Sin(w * 880f + .7f) * .22f
                    + Mathf.Sin(w * 1323f + 1.3f) * .08f;   // slightly detuned 3rd: shimmer
                float hum = Mathf.Sin(w * 110f) * .25f + Mathf.Sin(w * 220f) * .1f;
                float shimmer = 1f + .12f * Mathf.Sin(w * 7f);   // gentle 7 Hz wobble
                data[i] = (whine * shimmer + hum) * .5f;
            }
            AudioClip clip = AudioClip.Create("HoundElectricLayer", rate, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void UpdateElectric(bool occupied)
        {
            if (electric == null || vehicle == null || body == null) return;
            float lib = GameplayFeedback.Library != null ? GameplayFeedback.Library.masterVolume : 1f;
            float gain = lib * vehicle.SoundVolume;
            float speed = Mathf.Clamp01(body.linearVelocity.magnitude / Mathf.Max(1f, vehicle.MaximumForwardSpeed));
            float rpm = vehicle.NormalizedEngineRpm;
            float drive01 = Mathf.Clamp01(speed * .7f + rpm * .3f);
            // Upgraded engines whine a little louder and higher.
            float tierBoost = 1f + vehicle.EngineLevel * .15f;
            float load = vehicle.IsAccelerating ? 1f : .6f;
            float target = occupied
                ? (ElectricBaseVolume + ElectricSpeedVolume * drive01 * load) * tierBoost * gain : 0f;
            if (occupied && !electric.isPlaying) electric.Play();
            electric.volume = Mathf.MoveTowards(electric.volume, target, Time.deltaTime * .5f);
            float pitchBlend = 1f - Mathf.Exp(-6f * Time.deltaTime);
            electric.pitch = Mathf.Lerp(electric.pitch,
                Mathf.Lerp(.55f, 1.5f, drive01) + vehicle.EngineLevel * .05f, pitchBlend);
            if (!occupied && electric.volume <= 0f && electric.isPlaying) electric.Stop();
        }

        private AudioSource Loop(string id)
        {
            var cue = GameplayFeedback.Library != null ? GameplayFeedback.Library.Find(id) : null;
            if (cue == null || cue.clips.Length == 0) return null;
            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.clip = cue.clips[0];
            source.loop = true;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 5f;
            source.maxDistance = 65f;
            source.volume = 0f;
            return source;
        }

        private void Update()
        {
            if (body == null) return;
            bool pause = Time.timeScale <= 0f;
            if (paused != pause)
            {
                if (pause)
                {
                    if (idle != null) idle.Pause();
                    if (drive != null) drive.Pause();
                    if (electric != null) electric.Pause();
                }
                else
                {
                    if (idle != null) idle.UnPause();
                    if (drive != null) drive.UnPause();
                    if (electric != null) electric.UnPause();
                }
                paused = pause;
            }
            if (pause) return;
            bool occupied = seat != null ? seat.IsDriving : vehicle.InputEnabled;
            UpdateElectric(occupied);
            if (idle == null || drive == null) return;
            if (occupied != running)
            {
                running = occupied;
                GameplayFeedback.Sound(running ? "EngineStart" : "EngineStop", transform.position,
                    false, vehicle.SoundVolume);
                if (running) { idle.Play(); drive.Play(); }
            }
            float rpm = vehicle.NormalizedEngineRpm;
            float gain = GameplayFeedback.Library.masterVolume * vehicle.SoundVolume;
            float load = vehicle.IsAccelerating ? 1f : .65f;
            if (vehicle.IsShifting) load *= .5f;
            idle.volume = Mathf.MoveTowards(idle.volume, running ? Mathf.Lerp(.25f, .08f, rpm) * gain : 0f, Time.deltaTime);
            drive.volume = Mathf.MoveTowards(drive.volume, running ? rpm * .4f * load * gain : 0f, Time.deltaTime);
            float pitchBlend = 1f - Mathf.Exp(-10f * Time.deltaTime);
            idle.pitch = Mathf.Lerp(idle.pitch, Mathf.Lerp(.85f, 1.35f, rpm), pitchBlend);
            drive.pitch = Mathf.Lerp(drive.pitch, Mathf.Lerp(.7f, 1.65f, rpm), pitchBlend);
            if (!running && idle.volume <= 0f && drive.volume <= 0f) { idle.Stop(); drive.Stop(); }
        }

        private void OnDisable()
        {
            if (idle != null) idle.Stop();
            if (drive != null) drive.Stop();
            if (electric != null) { electric.Stop(); electric.volume = 0f; }
            running = false;
        }
    }
}
