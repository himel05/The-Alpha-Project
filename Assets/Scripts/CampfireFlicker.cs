using UnityEngine;

namespace AlphaProject
{
    // Soft flicker for the forest camp bonfire lights (added by Editor/ForestCamps.cs).
    [RequireComponent(typeof(Light))]
    public sealed class CampfireFlicker : MonoBehaviour
    {
        public float baseIntensity = 2.4f;
        public float variation = 0.35f;
        public float speed = 7f;

        private Light fireLight;
        private float seed;

        private void Awake()
        {
            fireLight = GetComponent<Light>();
            seed = Random.value * 100f;
        }

        private void Update()
        {
            float n = Mathf.PerlinNoise(seed, Time.time * speed) - 0.5f;
            fireLight.intensity = baseIntensity * (1f + n * 2f * variation);
        }
    }
}
