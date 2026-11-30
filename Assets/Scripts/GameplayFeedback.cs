using System.Collections.Generic;
using UnityEngine;

namespace AlphaProject
{
    // Scene-owned, bounded pools: effects never accumulate during sustained combat.
    public sealed class GameplayFeedback : MonoBehaviour
    {
        private static GameplayFeedback instance;
        private static GameplayFeedbackLibrary library;
        private readonly List<AudioSource> voices = new List<AudioSource>();
        private readonly Dictionary<string, int> lastClip = new Dictionary<string, int>();
        private readonly List<Burst> bursts = new List<Burst>();
        private bool paused;
        private sealed class Burst
        {
            public GameObject prefab, root;
            public ParticleSystem[] particles;
            public float until;
            public Transform follow;
            public Vector3 offset;
        }

        public static GameplayFeedbackLibrary Library => library != null ? library
            : library = Resources.Load<GameplayFeedbackLibrary>("GameplayFeedback");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { instance = null; library = null; }

        private static GameplayFeedback Instance
        {
            get
            {
                if (instance == null && Application.isPlaying && Library != null)
                {
                    instance = FindAnyObjectByType<GameplayFeedback>();
                    if (instance == null)
                        instance = new GameObject("Gameplay FX and Audio").AddComponent<GameplayFeedback>();
                }
                return instance;
            }
        }

        private void OnEnable()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            // Unity can reload scripts while playing. The nonserialized pool lists are rebuilt then.
            foreach (Transform child in transform) Destroy(child.gameObject);
            voices.Clear();
            bursts.Clear();
            lastClip.Clear();
            paused = false;
        }

        public static void Sound(string id, Vector3 position, bool local = false, float gain = 1f)
        {
            if (!Application.isPlaying || Time.timeScale <= 0f) return;
            GameplayFeedback self = Instance;
            var cue = Library != null ? Library.Find(id) : null;
            if (self == null || cue == null || cue.clips == null || cue.clips.Length == 0) return;
            AudioSource voice = self.voices.Find(v => !v.isPlaying);
            if (voice == null)
            {
                if (self.voices.Count >= 32) return;
                voice = new GameObject("SFX Voice").AddComponent<AudioSource>();
                voice.transform.SetParent(self.transform);
                voice.playOnAwake = false;
                voice.dopplerLevel = 0f;
                voice.rolloffMode = AudioRolloffMode.Linear;
                self.voices.Add(voice);
            }
            int index = Random.Range(0, cue.clips.Length);
            if (cue.clips.Length > 1 && self.lastClip.TryGetValue(id, out int last) && index == last)
                index = (index + 1) % cue.clips.Length;
            self.lastClip[id] = index;
            voice.transform.position = position;
            voice.clip = cue.clips[index];
            voice.volume = cue.volume * Library.masterVolume * gain;
            voice.pitch = Random.Range(0.96f, 1.04f);
            voice.spatialBlend = local ? 0f : 1f;
            voice.minDistance = 3f;
            voice.maxDistance = cue.distance;
            voice.Play();
        }

        public static void Shot(bool pistol, Vector3 position, Vector3 direction, Transform follow = null,
            bool local = false)
        {
            Sound(pistol ? "Pistol" : "Rifle", position, local);
            if (Library != null)
                Effect(Library.muzzleFlash, position, Quaternion.LookRotation(direction),
                    pistol ? 0.22f : 0.32f, 0.12f, follow);
        }

        public static void Hit(RaycastHit hit, bool flesh)
        {
            Sound(flesh ? "FleshHit" : "Impact", hit.point);
            if (Library != null)
                Effect(flesh ? Library.blood : Library.impact, hit.point + hit.normal * 0.025f,
                    Quaternion.FromToRotation(Vector3.up, hit.normal), flesh ? 0.35f : 0.3f, 1.2f);
        }

        public static void Build(Vector3 position)
        {
            Sound("Build", position);
            if (Library != null) Effect(Library.impact, position + Vector3.up * 0.15f,
                Quaternion.identity, 0.8f, 1.2f);
        }

        private static void Effect(GameObject prefab, Vector3 position, Quaternion rotation,
            float scale, float seconds, Transform follow = null)
        {
            GameplayFeedback self = Instance;
            if (self == null || prefab == null) return;
            Burst burst = self.bursts.Find(b => b.prefab == prefab && !b.root.activeSelf);
            if (burst == null)
            {
                if (self.bursts.Count >= 48) return;
                GameObject root = Instantiate(prefab, self.transform);
                burst = new Burst { prefab = prefab, root = root,
                    particles = root.GetComponentsInChildren<ParticleSystem>(true) };
                self.bursts.Add(burst);
            }
            burst.root.transform.SetPositionAndRotation(position, rotation);
            burst.root.transform.localScale = Vector3.one * scale;
            burst.follow = follow;
            burst.offset = follow != null ? follow.InverseTransformPoint(position) : Vector3.zero;
            burst.until = Time.time + seconds;
            burst.root.SetActive(true);
            foreach (ParticleSystem ps in burst.particles)
            {
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.Play(false);
            }
        }

        private void LateUpdate()
        {
            bool pause = Time.timeScale <= 0f;
            if (paused != pause)
            {
                foreach (AudioSource voice in voices)
                    if (pause) voice.Pause(); else voice.UnPause();
                paused = pause;
            }
            foreach (Burst burst in bursts)
            {
                if (!burst.root.activeSelf) continue;
                if (Time.time >= burst.until || (burst.follow != null && !burst.follow.gameObject.activeInHierarchy))
                    burst.root.SetActive(false);
                else if (burst.follow != null)
                    burst.root.transform.position = burst.follow.TransformPoint(burst.offset);
            }
        }
    }
}
