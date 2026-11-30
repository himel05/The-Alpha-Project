using UnityEngine;

namespace AlphaProject
{
    [RequireComponent(typeof(FirstPersonController), typeof(CharacterController))]
    public sealed class PlayerFootstepFeedback : MonoBehaviour
    {
        private FirstPersonController player;
        private CharacterController motor;
        private Vector3 previous;
        private float travelled;
        private float airborne;
        private bool grounded;

        private void Awake()
        {
            player = GetComponent<FirstPersonController>();
            motor = GetComponent<CharacterController>();
            previous = transform.position;
        }

        private void LateUpdate()
        {
            if (GameMenu.IsBlockingGameplay) return;
            Vector3 delta = transform.position - previous;
            previous = transform.position;
            if (!player.enabled || player.IsInVehicle || !motor.enabled || Time.timeScale <= 0f || delta.sqrMagnitude > 9f)
            { travelled = 0f; grounded = false; airborne = 0f; return; }
            bool onGround = motor.isGrounded;
            string surface = "Rock";
            if (Physics.Raycast(transform.position + Vector3.up * 0.2f, Vector3.down,
                out RaycastHit hit, 1.6f, ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                string label = hit.collider.name.ToLowerInvariant();
                if (hit.collider is TerrainCollider || label.Contains("grass")) surface = "Grass";
                else if (label.Contains("wood")) surface = "Wood";
                else if (label.Contains("metal") || hit.collider.GetComponentInParent<HoundV2Controller>() != null)
                    surface = "Metal";
            }
            if (!onGround) airborne += Time.deltaTime;
            if (onGround && !grounded && airborne > 0.18f)
            {
                GameplayFeedback.Sound("Land" + surface, transform.position, true);
                travelled = 0f;
            }
            if (onGround) airborne = 0f;
            if (onGround && grounded)
            {
                delta.y = 0f;
                travelled += delta.magnitude;
                bool running = delta.magnitude / Mathf.Max(Time.deltaTime, 0.001f) > 6f;
                if (travelled >= (running ? 2.5f : 2.1f))
                {
                    GameplayFeedback.Sound((running ? "Run" : "Walk") + surface, transform.position, true);
                    travelled = 0f;
                }
                if (delta.sqrMagnitude < 0.00001f) travelled = 0f;
            }
            grounded = onGround;
        }
    }
}
