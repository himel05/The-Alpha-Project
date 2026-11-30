using UnityEngine;

namespace AlphaProject
{
    [RequireComponent(typeof(Renderer))]
    public sealed class PrototypeTarget : MonoBehaviour
    {
        [SerializeField, Min(1f)] private float health = 100f;

        private Renderer targetRenderer;
        private MaterialPropertyBlock block;
        private float flashUntil;

        private void Awake()
        {
            targetRenderer = GetComponent<Renderer>();
            block = new MaterialPropertyBlock();
        }

        public void ApplyDamage(float amount)
        {
            health -= Mathf.Max(0f, amount);
            if (health <= 0f)
            {
                Destroy(gameObject);
                return;
            }

            flashUntil = Time.time + 0.12f;
            block.SetColor("_BaseColor", Color.white);
            targetRenderer.SetPropertyBlock(block);
        }

        private void Update()
        {
            if (flashUntil > 0f && Time.time >= flashUntil)
            {
                flashUntil = 0f;
                targetRenderer.SetPropertyBlock(null);
            }
        }
    }
}
