using System;
using UnityEngine;

namespace AlphaProject
{
    [CreateAssetMenu(menuName = "Alpha Project/Gameplay Feedback Library")]
    public sealed class GameplayFeedbackLibrary : ScriptableObject
    {
        [Serializable]
        public sealed class Sound
        {
            public string id;
            public AudioClip[] clips;
            [Range(0f, 1f)] public float volume = 0.5f;
            public float distance = 25f;
        }

        public Sound[] sounds;
        public GameObject muzzleFlash;
        public GameObject impact;
        public GameObject blood;
        public RuntimeAnimatorController hostileController;
        public GameObject[] hostileCharacters;
        [Range(0f, 1f)] public float masterVolume = 0.8f;

        public Sound Find(string id)
        {
            if (sounds != null)
                foreach (Sound sound in sounds)
                    if (sound.id == id) return sound;
            return null;
        }
    }
}
